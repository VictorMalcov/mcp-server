using Azure.AI.OpenAI;
using Azure.Identity;
using BitOfTech.Expenses.Agent;

//using BitOfTech.Expenses.Agent;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using ModelContextProtocol.Client;

// Models reply in Markdown with characters the default Windows console cannot render.
Console.OutputEncoding = System.Text.Encoding.UTF8;

var configuration = new ConfigurationBuilder()
    .SetBasePath(AppContext.BaseDirectory)
    .AddJsonFile("appsettings.json")
    .Build();

var mcpEndpoint = configuration["Mcp:Endpoint"]!;
var foundryEndpoint = configuration["Foundry:Endpoint"]!;
var deploymentName = configuration["Foundry:Deployment"]!;

// Http client transport for MCP client
await using var transport = new HttpClientTransport(new HttpClientTransportOptions
{
    Endpoint = new Uri(mcpEndpoint),
    Name = "bitoftech-expenses-client"
});

// Create MCP client
await using var mcpClient = await McpClient.CreateAsync(transport);

// List tools available on the MCP server.
var tools = await mcpClient.ListToolsAsync();

Console.WriteLine();
Console.WriteLine($"✅ Connected to {mcpClient.ServerInfo?.Name} at {mcpEndpoint}");
Console.WriteLine($"{tools.Count} tools are available:");
foreach(var tool in tools)
{
    Console.WriteLine($"   ⛏️ {tool.Name}");
    Console.WriteLine($"      {tool.Description}");
    Console.WriteLine();
}
Console.WriteLine();


// Chat client for Foundry (Azure OpenAI)
IChatClient chatClient = 
    new AzureOpenAIClient(
        endpoint: new Uri(foundryEndpoint),
        credential: new DefaultAzureCredential())
    .GetChatClient(deploymentName)
    .AsIChatClient();

var useAgentFramework = args.Contains("--agent");

Console.WriteLine(useAgentFramework
    ? "🤖 Mode: Microsoft.Agents.AI"
    : "🛠️ Mode: hand written tool loop");


if (useAgentFramework)
{
    // RUNNING THE AGENT FRAMEWORK LOOP

    AIAgent agent = chatClient.AsAIAgent(
        instructions: AgentInstructions.System,
        name: "expenses",
        tools: [.. tools]);

    var session = await agent.CreateSessionAsync();

    while (ReadInput() is { } input)
    {
        var response = await agent.RunAsync(new ChatMessage(ChatRole.User, input), session);
        Console.WriteLine();
        Console.WriteLine("---✅ Model answer:-------------------------------------------");
        Console.WriteLine();
        Console.WriteLine(response.Text);
        Console.WriteLine();
        Console.WriteLine("--------------------------------------------------------------");
        Console.WriteLine();
    }
}
else
{
    // RUNNING THE CUSTOM AGENT LOOP

    Console.WriteLine("ℹ️ Type a question, or an empty line to quit.");
    Console.WriteLine();

    var loop = new ToolLoop(chatClient, [.. tools]);

    while (ReadInput() is { } input)
    {
        await loop.RunTurnAsync(input);
        Console.WriteLine();
    }
}

static string? ReadInput()
{
    Console.Write("❓> ");
    var line = Console.ReadLine();
    return string.IsNullOrWhiteSpace(line) ? null : line;
}