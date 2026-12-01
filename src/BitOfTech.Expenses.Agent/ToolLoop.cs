using Microsoft.Extensions.AI;

namespace BitOfTech.Expenses.Agent;

// The tool calling loop, written out by hand so every step is visible.
// The numbered comments match the four steps described in the post.
public sealed class ToolLoop
{
    // The system prompt goes in once. Everything after it is appended as the conversation grows.
    private readonly List<ChatMessage> _messages =
        [new ChatMessage(ChatRole.System, AgentInstructions.System)];

    // The MCP tools go in as they arrived, because McpClientTool is already an AITool.
    private readonly ChatOptions _options;
    private readonly IChatClient _chatClient;
    private readonly IReadOnlyList<AITool> _tools;

    public ToolLoop(IChatClient chatClient, IReadOnlyList<AITool> tools)
    {
        _chatClient = chatClient;
        _tools = tools;
        _options = new()
        {
            Tools = [.. tools]
        };
    }

    public async Task RunTurnAsync(string userInput, CancellationToken cancellationToken = default)
    {
        _messages.Add(new ChatMessage(ChatRole.User, userInput));

        // One question can take several trips to the model, so keep going until it stops
        // asking for tools.
        while (true)
        {
            //LogMessages();

            // Step 1. Send the whole conversation and the tool list.
            var response = await _chatClient.GetResponseAsync(_messages, _options, cancellationToken);
            _messages.AddMessages(response);

            // Step 2. Read the reply. One reply can ask for several tools at once.
            var toolCalls = response.Messages
                .SelectMany(message => message.Contents)
                .OfType<FunctionCallContent>()
                .ToList();

            // No tool call means the model is answering, which is the only way out of the loop.
            if (toolCalls.Count == 0)
            {
                Console.WriteLine();
                Console.WriteLine("---✅ Model answer:-------------------------------------------");
                Console.WriteLine();
                Console.WriteLine(response.Text);
                Console.WriteLine();
                Console.WriteLine("--------------------------------------------------------------");
                Console.WriteLine();
                return;
            }

            var results = new List<AIContent>();

            foreach (var toolCall in toolCalls)
            {
                Console.WriteLine($"    🌐 tool call -> {toolCall.Name}({FormatArguments(toolCall.Arguments)})");

                // Model wants to call a tool by name. Find it in the list of tools we got from the MCP server,
                // and passed into this class.
                var tool = _tools.OfType<AIFunction>().FirstOrDefault(t => t.Name == toolCall.Name);

                // A model can ask for a tool that isn't there. Tell it so instead of throwing,
                // and it gets a chance to correct itself on the next trip.
                if (tool is null)
                {
                    results.Add(new FunctionResultContent(toolCall.CallId, $"No tool named {toolCall.Name}."));
                    continue;
                }

                // Step 3. Run the tool. This goes over HTTP to the MCP server.
                var arguments = new AIFunctionArguments(toolCall.Arguments);
                var result = await tool.InvokeAsync(arguments, cancellationToken);

                Console.WriteLine($"    💻 MCP response: {Truncate(result?.ToString(), 120)}");

                // CallId is what ties this result back to the request the model made.
                results.Add(new FunctionResultContent(toolCall.CallId, result));
            }

            // Step 4. Put the results into the conversation and go round again.
            _messages.Add(new ChatMessage(ChatRole.Tool, results));
        }
    }

    private void LogMessages()
    {
        Console.WriteLine();
        Console.WriteLine("🗨️ Sending conversation to the model:");
        for (int i = 0; i < _messages.Count; i++)
        {
            var message = _messages[i];
            if(message.Role == ChatRole.Tool)
            {
                var toolResults = message.Contents.OfType<FunctionResultContent>().ToList();
                Console.WriteLine($"   {i + 1}. {message.Role}: {toolResults.Count} tool results");
                foreach (var result in toolResults)
                {
                    Console.WriteLine($"      - {result.CallId}: {Truncate(result.Result?.ToString()), 110}");
                }
            }
            else
            {
                Console.WriteLine($"   {i + 1}. {message.Role}: {message.Text}");
            }
            //Console.WriteLine($"   {i + 1}. {message.Role}: {message.Text}");
        }
        Console.WriteLine();
    }

    private static string FormatArguments(IDictionary<string, object?>? arguments) =>
        arguments is null or { Count: 0 }
            ? string.Empty
            : string.Join(", ", arguments.Select(a => $"{a.Key}: {a.Value}"));

    private static string Truncate(string? text, int max = 160) =>
        text is null ? "null" : text.Length <= max ? text : text[..max] + " ...";
}