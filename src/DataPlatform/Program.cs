#pragma warning disable CA5394 // Random is fine for sample data generation

using Kuestenlogik.Surgewave.Client.Native;
using Kuestenlogik.Surgewave.Client.Native.Commands;
using Kuestenlogik.Surgewave.Client.Native.Operations.Admin;
using Kuestenlogik.Surgewave.Client.Security;
using Kuestenlogik.Surgewave.Core.Storage;
using Kuestenlogik.Surgewave.Protocol.Native;
using Kuestenlogik.Surgewave.Runtime;
using Microsoft.Extensions.Configuration;
using Spectre.Console;

// ═══════════════════════════════════════════════════════════════════════
// Shared Data Platform -- ACL & Security (Multi-Team)
// ═══════════════════════════════════════════════════════════════════════
// 3 teams (Frontend, Backend, Analytics) share a Surgewave cluster with
// different access rights. Each team signs in with a user of its own,
// and the broker decides what that user may do.
// ═══════════════════════════════════════════════════════════════════════

AnsiConsole.Write(new FigletText("Data Platform").Color(Color.Magenta1));
AnsiConsole.MarkupLine("[grey]Multi-Team ACL & Security Demo[/]\n");

// ── Topic and team definitions ───────────────────────────────────────

var topics = new[]
{
    ("user-events",       "Frontend writes, Backend/Analytics reads"),
    ("order-events",      "Backend writes, Analytics reads"),
    ("analytics-results", "Analytics writes, Frontend reads"),
    ("internal-metrics",  "Backend only (read/write)")
};

var teams = new[]
{
    new TeamConfig("Frontend",  "cyan",    [("user-events", "WRITE"), ("analytics-results", "READ")]),
    new TeamConfig("Backend",   "green",   [("user-events", "READ"), ("order-events", "WRITE"), ("internal-metrics", "READ/WRITE")]),
    new TeamConfig("Analytics", "yellow",  [("user-events", "READ"), ("order-events", "READ"), ("analytics-results", "WRITE")])
};

var dataScienceTeam = new TeamConfig("DataScience", "magenta",
    [("user-events", "READ"), ("order-events", "READ"), ("analytics-results", "READ")]);

// ── Start embedded broker with security ──────────────────────────────

AnsiConsole.MarkupLine("[yellow]Starting embedded Surgewave broker with SASL and ACLs enabled...[/]");

// One user per team, and an administrator who makes the topics and the rules. The passwords are for this demo only.
var security = new Dictionary<string, string?>
{
    ["Security:SaslEnabled"] = "true",
    ["Security:AclEnabled"] = "true",
    ["Security:SuperUsers:0"] = "User:admin"
};
string[] users = ["admin", .. teams.Append(dataScienceTeam).Select(team => team.Name)];
for (var i = 0; i < users.Length; i++)
    security[$"Security:Users:{i}"] = $"{users[i]}:{PasswordOf(users[i])}";

await using var surgewave = await SurgewaveRuntime.CreateBuilder()
    .WithPort(0)
    .WithStorageEngine(StorageEngines.Memory)
    .WithConfiguration(new ConfigurationBuilder().AddInMemoryCollection(security).Build())
    .Build()
    .StartAsync();

AnsiConsole.MarkupLine("[green]Broker started on port {0} (SASL and ACLs enabled)[/]\n", surgewave.Port);

await using var admin = await SignInAsync(surgewave.BootstrapServers, "admin");
foreach (var (name, _) in topics)
{
    await admin.Topics.CreateAsync(name, 1);
}

// ── Display topic structure ──────────────────────────────────────────

AnsiConsole.MarkupLine("[blue]== Phase 1: Topic Structure ==[/]\n");

var topicTable = new Table()
    .Border(TableBorder.Rounded)
    .AddColumn("Topic")
    .AddColumn("Description");

foreach (var (name, description) in topics)
{
    topicTable.AddRow($"[bold]{name}[/]", description);
}

AnsiConsole.Write(topicTable);

// ── Display ACL rules ────────────────────────────────────────────────

AnsiConsole.MarkupLine("\n[blue]== Phase 2: ACL Rules ==[/]\n");

var aclTable = new Table()
    .Border(TableBorder.Rounded)
    .AddColumn("Team")
    .AddColumn("Topic")
    .AddColumn("Permission")
    .AddColumn("Effect");

foreach (var team in teams)
{
    foreach (var (topic, permission) in team.Permissions)
    {
        aclTable.AddRow(
            $"[{team.Color}]{team.Name}[/]",
            topic,
            permission,
            "[green]ALLOW[/]");
    }

    // Show denied topics
    var allowedTopics = team.Permissions.Select(p => p.Topic).ToHashSet();
    foreach (var (topicName, _) in topics)
    {
        if (!allowedTopics.Contains(topicName))
        {
            aclTable.AddRow(
                $"[{team.Color}]{team.Name}[/]",
                topicName,
                "ALL",
                "[red]DENY[/]");
        }
    }
}

AnsiConsole.Write(aclTable);

foreach (var team in teams)
{
    await GrantAsync(admin, team);
}

AnsiConsole.MarkupLine("[grey]The rules are in the broker. What no rule allows is denied.[/]");

// ── Demonstrate access control ───────────────────────────────────────

AnsiConsole.MarkupLine("\n[blue]== Phase 3: Access Control Demonstration ==[/]\n");

// Every team tries every operation, and the broker answers. An answer other than the one the rules above call for
// ends the sample with an error.
var accessResults = new List<AccessTestResult>();

// Test each team's access
foreach (var team in teams)
{
    AnsiConsole.MarkupLine("[{0}]--- Team {1} ---[/]", team.Color, team.Name);
    await using var client = await SignInAsync(surgewave.BootstrapServers, team.Name);

    foreach (var (topicName, _) in topics)
    {
        var allowedOps = team.Permissions
            .Where(p => p.Topic == topicName)
            .Select(p => p.Permission)
            .ToList();

        // Test WRITE
        var canWrite = allowedOps.Any(p => p is "WRITE" or "READ/WRITE");
        await TestAccess(client, team.Name, team.Color, topicName, "WRITE", canWrite, accessResults);

        // Test READ
        var canRead = allowedOps.Any(p => p is "READ" or "READ/WRITE");
        await TestAccess(client, team.Name, team.Color, topicName, "READ", canRead, accessResults);
    }

    AnsiConsole.WriteLine();
}

// ── Access results matrix ────────────────────────────────────────────

AnsiConsole.MarkupLine("[blue]== Phase 4: Permission Matrix ==[/]\n");

var matrixTable = new Table()
    .Border(TableBorder.Double)
    .AddColumn("Topic");

foreach (var team in teams)
{
    matrixTable.AddColumn($"[{team.Color}]{team.Name}[/]");
}

foreach (var (topicName, _) in topics)
{
    var row = new List<string> { $"[bold]{topicName}[/]" };

    foreach (var team in teams)
    {
        var teamResults = accessResults
            .Where(r => r.Team == team.Name && r.Topic == topicName)
            .ToList();

        var readResult = teamResults.FirstOrDefault(r => r.Operation == "READ");
        var writeResult = teamResults.FirstOrDefault(r => r.Operation == "WRITE");

        var readIcon = readResult?.Allowed == true ? "[green]R[/]" : "[red].[/]";
        var writeIcon = writeResult?.Allowed == true ? "[green]W[/]" : "[red].[/]";

        row.Add($"{readIcon} {writeIcon}");
    }

    matrixTable.AddRow(row.ToArray());
}

AnsiConsole.Write(matrixTable);
AnsiConsole.MarkupLine("[grey]R = Read allowed, W = Write allowed, . = Denied[/]\n");

// ── Phase 5: Add a new team ──────────────────────────────────────────

AnsiConsole.MarkupLine("[blue]== Phase 5: Adding New Team (DataScience) ==[/]\n");

await GrantAsync(admin, dataScienceTeam);

AnsiConsole.MarkupLine("[magenta]New team: DataScience[/]");
AnsiConsole.MarkupLine("[grey]  Permissions: READ on user-events, order-events, analytics-results[/]");
AnsiConsole.MarkupLine("[grey]  No WRITE access to any topic (read-only analytics)[/]\n");

var newTeamTable = new Table()
    .Border(TableBorder.Rounded)
    .AddColumn("Topic")
    .AddColumn("Permission")
    .AddColumn("Effect");

foreach (var (topic, permission) in dataScienceTeam.Permissions)
{
    newTeamTable.AddRow(topic, permission, "[green]ALLOW[/]");
}

foreach (var (topicName, _) in topics)
{
    if (!dataScienceTeam.Permissions.Any(p => p.Topic == topicName))
    {
        newTeamTable.AddRow(topicName, "ALL", "[red]DENY[/]");
    }
}

AnsiConsole.Write(new Panel(newTeamTable)
    .Header("[magenta]DataScience Team Permissions[/]")
    .BorderColor(Color.Magenta1));

// Verify DataScience access
AnsiConsole.MarkupLine("\n[grey]Verifying DataScience access...[/]\n");
await using var dataScience = await SignInAsync(surgewave.BootstrapServers, dataScienceTeam.Name);

foreach (var (topicName, _) in topics)
{
    var allowedOps = dataScienceTeam.Permissions
        .Where(p => p.Topic == topicName)
        .Select(p => p.Permission)
        .ToList();

    var canRead = allowedOps.Any(p => p is "READ" or "READ/WRITE");
    await TestAccess(dataScience, dataScienceTeam.Name, dataScienceTeam.Color,
        topicName, "READ", canRead, accessResults);

    var canWrite = allowedOps.Any(p => p is "WRITE" or "READ/WRITE");
    await TestAccess(dataScience, dataScienceTeam.Name, dataScienceTeam.Color,
        topicName, "WRITE", canWrite, accessResults);
}

// ── Updated permission matrix ────────────────────────────────────────

AnsiConsole.MarkupLine("\n[blue]== Updated Permission Matrix (with DataScience) ==[/]\n");

var allTeams = teams.Append(dataScienceTeam).ToArray();

var updatedMatrix = new Table()
    .Border(TableBorder.Double)
    .AddColumn("Topic");

foreach (var team in allTeams)
{
    updatedMatrix.AddColumn($"[{team.Color}]{team.Name}[/]");
}

foreach (var (topicName, _) in topics)
{
    var row = new List<string> { $"[bold]{topicName}[/]" };

    foreach (var team in allTeams)
    {
        var teamResults = accessResults
            .Where(r => r.Team == team.Name && r.Topic == topicName)
            .ToList();

        var readResult = teamResults.FirstOrDefault(r => r.Operation == "READ");
        var writeResult = teamResults.FirstOrDefault(r => r.Operation == "WRITE");

        var readIcon = readResult?.Allowed == true ? "[green]R[/]" : "[red].[/]";
        var writeIcon = writeResult?.Allowed == true ? "[green]W[/]" : "[red].[/]";

        row.Add($"{readIcon} {writeIcon}");
    }

    updatedMatrix.AddRow(row.ToArray());
}

AnsiConsole.Write(updatedMatrix);
AnsiConsole.MarkupLine("[grey]R = Read allowed, W = Write allowed, . = Denied[/]\n");

// ── Summary ──────────────────────────────────────────────────────────

AnsiConsole.MarkupLine("[blue]== Summary ==[/]\n");

var summaryTable = new Table()
    .Border(TableBorder.Rounded)
    .AddColumn("Concept")
    .AddColumn("Description");

summaryTable.AddRow("ACL Rules", "Per-topic, per-team read/write permissions");
summaryTable.AddRow("Access Enforcement", "The broker refuses what no rule allows");
summaryTable.AddRow("Least Privilege", "Each team gets only needed access");
summaryTable.AddRow("Dynamic Teams", "New teams can be added without downtime");
summaryTable.AddRow("Permission Matrix", "Visual overview of who can access what");
summaryTable.AddRow("Audit Trail", "The broker logs what it refused");

AnsiConsole.Write(new Panel(summaryTable)
    .Header("[magenta]ACL & Security Concepts Demonstrated[/]")
    .BorderColor(Color.Magenta1));

var wrong = accessResults.Where(r => r.Allowed != r.Expected).ToList();
foreach (var result in wrong)
{
    AnsiConsole.MarkupLine("[red]{0} {1} {2}: allowed is {3}, the rules say {4}[/]",
        result.Team, result.Operation, result.Topic, result.Allowed, result.Expected);
}

if (wrong.Count > 0)
{
    return 1;
}

AnsiConsole.MarkupLine("\n[green]Data Platform ACL demo completed![/]");
return 0;

// ═══════════════════════════════════════════════════════════════════════
// Helper methods
// ═══════════════════════════════════════════════════════════════════════

static string PasswordOf(string user) => $"{user}-demo";

static async Task<SurgewaveNativeClient> SignInAsync(string bootstrapServers, string user)
{
    var client = new SurgewaveNativeClient(bootstrapServers) { Sasl = SaslOptions.From("PLAIN", user, PasswordOf(user)) };
    await client.ConnectAsync();
    return client;
}

static async Task GrantAsync(SurgewaveNativeClient admin, TeamConfig team)
{
    var rules = team.Permissions.SelectMany(p => p.Permission.Split('/').Select(operation => new AclEntry
    {
        ResourceType = AclResourceType.Topic,
        ResourceName = p.Topic,
        PatternType = AclPatternType.Literal,
        Principal = $"User:{team.Name}",
        Host = "*",
        Operation = operation == "READ" ? AclOperation.Read : AclOperation.Write,
        Permission = AclPermission.Allow
    }));

    foreach (var made in await admin.Admin.CreateAclsAsync([.. rules]))
    {
        if (made.ErrorCode != SurgewaveErrorCode.None)
        {
            throw new InvalidOperationException($"A rule of {team.Name} was not made: {made.ErrorCode}");
        }
    }
}

static async Task TestAccess(
    SurgewaveNativeClient client,
    string teamName,
    string teamColor,
    string topic,
    string operation,
    bool expected,
    List<AccessTestResult> results)
{
    var allowed = true;
    try
    {
        if (operation == "WRITE")
        {
            await client.Messaging.SendAsync(topic, 0, $"{teamName}-key", $"Test message from {teamName}");
        }
        else
        {
            await client.Messaging.ReceiveAsync(topic, 0, 0);
        }
    }
    catch (Exception refused) when (refused.Message.Contains($"{SurgewaveErrorCode.AuthorizationFailed}", StringComparison.Ordinal))
    {
        allowed = false;
    }

    results.Add(new AccessTestResult(teamName, topic, operation, allowed, expected));
    AnsiConsole.MarkupLine("  [{0}]{1}[/] {2} {3}: {4}",
        teamColor, teamName, operation, topic, allowed ? "[green]ALLOWED[/]" : "[red]ACCESS DENIED[/]");
}

// ═══════════════════════════════════════════════════════════════════════
// Domain types
// ═══════════════════════════════════════════════════════════════════════

sealed record TeamConfig(string Name, string Color, (string Topic, string Permission)[] Permissions);
sealed record AccessTestResult(string Team, string Topic, string Operation, bool Allowed, bool Expected);
