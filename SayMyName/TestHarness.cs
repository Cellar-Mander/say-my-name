using System;
using System.Collections.Generic;
using Dalamud.Game.Chat;
using Dalamud.Game.Text;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Game.Text.SeStringHandling.Payloads;
using SayMyName.Core;

namespace SayMyName;

/// <summary>
/// Dev-plugin helper for the smoke checklist (docs/smoke-test.md): puts fake player messages into
/// chat and logs when each comes back through the chat events the triggers listen on, can pretend an
/// injected sender is targeting you or is your target, and gives Dalamud's self-test window the
/// automatable solo checklist cases (TestHarness.SelfTest.cs).
/// </summary>
public sealed partial class TestHarness : IDisposable
{
    // Chat replies carry it as Dalamud's message tag and log lines start with it the same way, so both read "[Test harness] ..."
    private const string Tag = "Test harness";

    public const string Usage = "inject <channel> <First> <Last> <message> | targeting-me [<First> <Last>] | my-target [<First> <Last>]";

    private readonly Configuration configuration;
    private readonly AlertSound alertSound;
    private readonly TargetedAlert targetedAlert;
    private readonly Func<bool> settingsOpen;

    // Texts injected but not yet seen; a handful at most, only touched on the framework thread
    private readonly HashSet<string> pending = [];
    // Texts whose shown sender is replaced when they come back, as a plugin rewriting names would
    private readonly HashSet<string> rewriteSender = [];

    private string? fakeTargeter;
    private string? fakeTarget;

    public TestHarness(Configuration configuration, AlertSound alertSound, TargetedAlert targetedAlert, Func<bool> settingsOpen)
    {
        this.configuration = configuration;
        this.alertSound = alertSound;
        this.settingsOpen = settingsOpen;
        this.targetedAlert = targetedAlert;
        targetedAlert.FakeTargetingYou = name => name == fakeTargeter;
        targetedAlert.FakeYourTarget = name => name == fakeTarget;
        Plugin.ChatGui.ChatMessage += OnChatMessage;
        Plugin.ChatGui.ChatMessageUnhandled += OnChatMessageUnhandled;
    }

    public void Dispose()
    {
        EndSelfTest();
        Plugin.ChatGui.ChatMessage -= OnChatMessage;
        Plugin.ChatGui.ChatMessageUnhandled -= OnChatMessageUnhandled;
        targetedAlert.FakeTargetingYou = null;
        targetedAlert.FakeYourTarget = null;
    }

    /// <summary>Runs a harness subcommand; false if <paramref name="args"/> isn't one, so it can mean something else.</summary>
    public bool Handle(string args)
    {
        var (command, rest) = args.Split(' ', 2, StringSplitOptions.TrimEntries) switch
        {
            [var c] => (c, ""),
            [var c, var r] => (c, r),
            _ => ("", ""),
        };

        var ok = command.ToLowerInvariant() switch
        {
            "inject" => Inject(rest, out _),
            // Lines from this name pass the You trigger's "sender is targeting you" check
            "targeting-me" => SetFakeName(rest, ref fakeTargeter, "to target you"),
            // Lines from this name pass the Target Speaks trigger's "sender is your target" check
            "my-target" => SetFakeName(rest, ref fakeTarget, "to be your target"),
            _ => (bool?)null,
        };

        if (ok == false)
        {
            Plugin.ChatGui.PrintError($"Usage: /saymyname {Usage}", Tag);
        }
        return ok != null;
    }

    /// <summary>Queues "&lt;channel&gt; &lt;First&gt; &lt;Last&gt; &lt;message&gt;" as a chat line; false if malformed.</summary>
    /// <param name="shown">The line's message text as the chat events will see it.</param>
    private bool Inject(string args, out string shown)
    {
        shown = "";
        var parts = args.Split(' ', 4, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length < 4)
        {
            return false;
        }
        XivChatType type;
        if (Enum.TryParse<ChatChannel>(parts[0], ignoreCase: true, out var channel) && Enum.IsDefined(channel))
        {
            type = ChatChannels.ToChatType(channel);
        }
        // Cross-world party lines count as Party, so they have no channel of their own to name
        else if (parts[0].Equals(nameof(XivChatType.CrossParty), StringComparison.OrdinalIgnoreCase))
        {
            type = XivChatType.CrossParty;
        }
        else
        {
            return false;
        }

        // Other players' lines carry a player link, so give the fake sender one on your world.
        // PlayerPayload encodes the name text and link terminator itself; adding them again doubles the name.
        var name = $"{parts[1]} {parts[2]}";
        shown = InjectLine(type, new SeString(new PlayerPayload(name, Plugin.PlayerState.CurrentWorld.RowId)), parts[3]);
        return true;
    }

    // Builds the message as the game sends it, as the game's LogKind formats differ: a custom emote shows
    // the sender then the message with nothing between, the game's message starting with the space; a
    // standard emote shows only the message, which starts with the emoter's name.
    // Returns the message text as the chat events see it, decoded from bytes, where a player link's name is text.
    private string InjectLine(XivChatType type, SeString sender, string text)
    {
        var message = type switch
        {
            XivChatType.CustomEmote => new SeString(new TextPayload($" {text}")),
            XivChatType.StandardEmote => new SeStringBuilder().Append(sender).AddText($" {text}").Build(),
            _ => new SeString(new TextPayload(text)),
        };
        var shown = SeString.Parse(message.Encode()).TextValue;
        pending.Add(shown);
        Plugin.ChatGui.Print(new XivChatEntry
        {
            Type = type,
            Name = sender,
            Message = message,
        });
        Plugin.Log.Information($"[{Tag}] injected {type} from {sender.TextValue}: {shown}");
        return shown;
    }

    // Sets the name to "<First> <Last>", or clears it given nothing; false for any other arguments
    private static bool SetFakeName(string args, ref string? name, string pretending)
    {
        var parts = args.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length is not (0 or 2))
        {
            return false;
        }

        name = parts.Length == 2 ? $"{parts[0]} {parts[1]}" : null;
        Plugin.ChatGui.Print($"{name ?? "nobody"} is pretending {pretending}", Tag);
        return true;
    }

    private void OnChatMessage(IHandleableChatMessage message)
    {
        SelfTestSaw(message, unhandled: false);
        if (rewriteSender.Remove(message.Message.TextValue))
        {
            message.Sender = new SeString(new TextPayload("Random Name"));
        }
        if (pending.Contains(message.Message.TextValue))
        {
            Plugin.Log.Information($"[{Tag}] ChatMessage got {message.LogKind} from {message.Sender.TextValue}: {message.Message.TextValue}");
        }
    }

    private void OnChatMessageUnhandled(IChatMessage message)
    {
        SelfTestSaw(message, unhandled: true);
        if (pending.Remove(message.Message.TextValue))
        {
            Plugin.Log.Information($"[{Tag}] ChatMessageUnhandled got {message.LogKind} (source={message.SourceKind}) from {message.Sender.TextValue}");
        }
    }
}
