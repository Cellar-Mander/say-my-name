using System;
using Dalamud.Game.Chat;
using SayMyName.Core;
using Serilog.Events;

namespace SayMyName;

/// <summary>
/// Alerts when another player says your name or a nickname (Name trigger) or one of your custom words or
/// phrases (Custom trigger), on a channel that trigger listens on: plays the alert sound, colours
/// the matched words in the chat line, and colours the inactive chat tabs that show it.
/// </summary>
public sealed class TextAlert : IDisposable
{
    private readonly Configuration configuration;
    private readonly AlertSound sound;
    private readonly ChatHighlighter highlighter;
    private readonly TabHighlighter tabs;
    private readonly TextRules rules;

    public TextAlert(Configuration configuration, AlertSound sound, ChatHighlighter highlighter, TabHighlighter tabs)
    {
        this.configuration = configuration;
        this.sound = sound;
        this.highlighter = highlighter;
        this.tabs = tabs;
        rules = new TextRules(configuration);
        // Dalamud's place for formatting a line; skipped for a line another plugin has already hidden
        Plugin.ChatGui.CheckMessageHandled += OnCheckMessageHandled;
        // Unhandled only: a message another plugin has hidden shouldn't alert
        Plugin.ChatGui.ChatMessageUnhandled += OnChatMessage;
    }

    public void Dispose()
    {
        Plugin.ChatGui.CheckMessageHandled -= OnCheckMessageHandled;
        Plugin.ChatGui.ChatMessageUnhandled -= OnChatMessage;
    }

    private void OnChatMessage(IChatMessage message)
    {
        if (!(configuration.PlaySound || tabs.Enabled) || !Listening(message, out var channel, out var listening, out var you, out var fromYou))
        {
            return;
        }

        var text = message.Message.TextValue;
        var (nameMatched, customMatched) = rules.Match(listening, fromYou, text, you, CurrentLists());

        if (Plugin.Log.MinimumLogLevel <= LogEventLevel.Verbose)
        {
            Plugin.Log.Verbose($"Name/Custom trigger: {channel} source={message.SourceKind} sender={ChatLines.Escape(message.Sender.TextValue)} " +
                $"fromYou={fromYou} name={nameMatched} custom={customMatched} text={ChatLines.Escape(text)}");
        }

        if (nameMatched || customMatched)
        {
            sound.Alert();
            tabs.Alert();
        }
    }

    private void OnCheckMessageHandled(IHandleableChatMessage message)
    {
        if (!highlighter.Enabled
            || !Listening(message, out _, out var listening, out var you, out var fromYou)
            || fromYou)
        {
            return;
        }

        var text = highlighter.Begin(message.Message);
        var lists = CurrentLists();
        if (listening.Name)
        {
            rules.NameMatcherFor(you, lists).FindAll(text, highlighter.Matches);
        }
        if (listening.Custom)
        {
            rules.CustomMatcherFor(lists).FindAll(text, highlighter.Matches);
        }
        highlighter.Apply(message);
    }

    // Whether either text trigger listens on this line's channel, and which
    private bool Listening(IChatMessage message, out ChatChannel channel, out TextTriggers listening, out string you, out bool fromYou)
    {
        listening = default;
        fromYou = false;
        you = "";
        if (ChatChannels.FromChatType(message.LogKind) is not { } c)
        {
            channel = default;
            return false;
        }

        channel = c;
        listening = rules.Listening(channel);
        if (!listening.Any)
        {
            return false;
        }

        you = Plugin.PlayerState.CharacterName;
        fromYou = ChatLines.IsFromYou(message, you);
        return true;
    }

    // The logged-in character's lists; empty when none is logged in
    private CharacterLists CurrentLists() => configuration.ListsFor(Plugin.PlayerState.ContentId);
}
