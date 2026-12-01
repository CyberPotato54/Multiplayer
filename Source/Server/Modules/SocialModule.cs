using System.Runtime.CompilerServices;
using Multiplayer.Common;
using Multiplayer.Common.Social;
using Multiplayer.Server.Notes;
using Multiplayer.Server.Social;

namespace Multiplayer.Server.Modules;

/// <summary>
/// The social module. AfterLoad creates the <see cref="SocialService"/> of a standalone server, registers /distress and
/// /report and adds the once-a-second handler; Stopped flushes the stores of the social tasks. It runs after the notes
/// module, whose journal it uses. A hosted game runs no module and gets no command.
/// </summary>
public static class SocialModule
{
    private static readonly ConditionalWeakTable<MultiplayerServer, SocialService> Services = new();
    private static readonly ConditionalWeakTable<MultiplayerServer, StatusProbeAnswerer> Probes = new();

    public static void BeforeLoad(ServerHost host) { }

    public static void AfterLoad(ServerHost host)
    {
        var server = host.Server;
        if (!server.IsStandaloneServer) return;

        // The pre-login status answer. It needs nothing of the notes module, so it comes first.
        var answerer = new StatusProbeAnswerer(() => Environment.TickCount64);
        answerer.Refresh(server);
        Probes.Remove(server);
        Probes.Add(server, answerer);
        server.statusProbe = answerer.Answer;
        server.EverySecond += () =>
        {
            answerer.Refresh(server);
            answerer.OnSecond();
        };

        var journal = NotesModule.For(server)?.Journal;
        if (journal == null)
        {
            ServerLog.Error("Social: the notes module is not loaded, so the social features are off.");
            return;
        }

        SocialService service = null!;
        var gate = new ReportGate(() => service.Seconds);
        service = new SocialService(server, journal, gate);
        Services.Remove(server);
        Services.Add(server, service);

        var links = new DiscordLinks(Path.Combine(host.DataDir, DiscordLinks.FileName));
        links.Load();
        service.Links = links;
        service.AddStore(links.Store);
        var file = new SocialFile(Path.Combine(host.DataDir, SocialFile.FileName));
        var plans = new PlanStore(file);
        service.File = file;
        service.Plans = plans;
        service.AddStore(file.Store);
        var board = new BoardStore(file);
        service.Board = board;
        service.BoardInfo = new BoardService(server, service);
        PageModule.For(server)?.Register(PageKind.Board, service.BoardInfo.Rows);
        PageModule.For(server)?.Register(PageKind.Summary, service.SummaryRows);
        var chronicle = new ChronicleService(server, service, file);
        service.Chronicle = chronicle;
        server.events.Raised += chronicle.OnEvent;
        PageModule.For(server)?.Register(PageKind.Chronicle, chronicle.Rows);
        Register(server, "chronicle", new ChronicleCommand(chronicle), ChronicleTexts.Description, "chronicle");
        file.Load();   // every section is registered by now
        Register(server, "need", new BoardPostCommand(server, service, BoardKind.Need), BoardTexts.NeedDescription, "need <text>");
        Register(server, "spare", new BoardPostCommand(server, service, BoardKind.Spare), BoardTexts.SpareDescription, "spare <text>");
        Register(server, "board", new BoardCommand(server, service), BoardTexts.Description,
            "board | board remove <n> | board done <n>");
        Register(server, "knock", new KnockCommand(server, service), SocialTexts.KnockDescription, "knock <name> [text]");
        Register(server, "plan", new PlanCommand(server, service), PlanTexts.Description,
            "plan | plan <when> [note] | plan cancel [n]");
        Register(server, "in", new PlanAnswerCommand(server, service, true), PlanTexts.InDescription, "in [n]");
        Register(server, "out", new PlanAnswerCommand(server, service, false), PlanTexts.OutDescription, "out [n]");
        Register(server, "discord", new DiscordCommand(links), SocialTexts.DiscordDescription, "discord <id> | discord off");
        Register(server, "distress", new DistressCommand(service), SocialTexts.DistressDescription, "distress");
        Register(server, "report", new ReportCommand(service), SocialTexts.ReportDescription, "report death <pawn id>");
        server.EverySecond += service.OnSecond;
    }

    /// <summary>The service of a server, or null on a hosted game.</summary>
    public static SocialService? For(MultiplayerServer server) =>
        Services.TryGetValue(server, out var service) ? service : null;

    /// <summary>The status answerer of a server, or null on a hosted game.</summary>
    public static StatusProbeAnswerer? ProbeFor(MultiplayerServer server) =>
        Probes.TryGetValue(server, out var answerer) ? answerer : null;

    public static void Started(ServerHost host) { }

    public static void Stopped(ServerHost host)
    {
        if (Probes.TryGetValue(host.Server, out var answerer))
        {
            answerer.Stop();
            host.Server.statusProbe = null;
        }

        if (Services.TryGetValue(host.Server, out var service)) service.Flush();
    }

    private static void Register(MultiplayerServer server, string name, Multiplayer.Common.ChatCommands.IChatCommand command,
        string description, string usage)
    {
        if (server.chatCmdManager.TryGetCommandInfo(name, out _))
            ServerLog.Error($"Command {name} is already registered; the social module left it in place.");
        else
            server.RegisterChatCommand(new[] { name }, command, description, usage);
    }
}
