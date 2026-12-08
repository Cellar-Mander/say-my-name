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
        if (!(configuration.PlaySound || tabs.Enabled) || Listening(message) is not { } line)
        {
            return;
        }

        var text = message.Message.TextValue;
        var (nameMatched, customMatched) = rules.Match(line.Listening, line.FromYou, text, line.You, CurrentLists());

        if (Plugin.Log.MinimumLogLevel <= LogEventLevel.Verbose)
        {
            Plugin.Log.Verbose($"Name/Custom trigger: {line.Channel} source={message.SourceKind} sender={ChatLines.Escape(message.Sender.TextValue)} " +
                $"fromYou={line.FromYou} name={nameMatched} custom={customMatched} text={ChatLines.Escape(text)}");
        }

        if (nameMatched || customMatched)
        {
            sound.Alert();
            tabs.Alert();
        }
    }

    private void OnCheckMessageHandled(IHandleableChatMessage message)
    {
        if (!highlighter.Enabled || Listening(message) is not { FromYou: false } line)
        {
            return;
        }

        var text = highlighter.Begin(message.Message);
        var lists = CurrentLists();
        if (line.Listening.Name)
        {
            rules.NameMatcherFor(line.You, lists).FindAll(text, highlighter.Matches);
        }
        if (line.Listening.Custom)
        {
            rules.CustomMatcherFor(lists).FindAll(text, highlighter.Matches);
        }
        highlighter.Apply(message);
    }

    // A line on a channel either text trigger listens on: which of them listen, and who sent it
    private readonly record struct TextLine(ChatChannel Channel, TextTriggers Listening, string You, bool FromYou);

    // Null when neither text trigger listens on the line's channel
    private TextLine? Listening(IChatMessage message)
    {
        if (ChatChannels.FromChatType(message.LogKind) is not { } channel)
        {
            return null;
        }

        var listening = rules.Listening(channel);
        if (!listening.Any)
        {
            return null;
        }

        var you = Plugin.PlayerState.CharacterName;
        return new TextLine(channel, listening, you, ChatLines.IsFromYou(message, you));
    }

    // The logged-in character's lists; empty when none is logged in
    private CharacterLists CurrentLists() => configuration.ListsFor(Plugin.PlayerState.ContentId);
}
