namespace SayMyName.Core;

/// <summary>Which of the Name and Custom triggers listen on a channel.</summary>
public readonly record struct TextTriggers(bool Name, bool Custom)
{
    public bool Any => Name || Custom;
}

/// <summary>
/// The Name and Custom triggers' rules for one chat line, with the matchers built from the settings.
/// The matchers are rebuilt only when their input or case setting changes, not per message.
/// </summary>
public sealed class TextRules(ConfigurationBase configuration)
{
    // Null until first asked for
    private NameMatcher? nameMatcher;
    private NameMatcher? customMatcher;

    public TextTriggers Listening(ChatChannel channel) => new(Listens(TriggerKind.Name, channel), Listens(TriggerKind.Custom, channel));

    /// <summary>
    /// Which trigger <paramref name="text"/> sets off: neither for the player's own line, and Custom only
    /// when Name doesn't, so a line matching both is one alert.
    /// </summary>
    /// <param name="you">The logged-in character's name; empty when none is.</param>
    /// <param name="lists">The logged-in character's nicknames and custom words.</param>
    public (bool Name, bool Custom) Match(TextTriggers listening, bool fromYou, ReadOnlySpan<char> text, string you, CharacterLists lists)
    {
        var name = listening.Name && !fromYou && NameMatcherFor(you, lists).IsMatch(text);
        var custom = listening.Custom && !fromYou && !name && CustomMatcherFor(lists).IsMatch(text);
        return (name, custom);
    }

    // Nicknames by reference, as for custom words below
    public NameMatcher NameMatcherFor(string you, CharacterLists lists)
    {
        if (nameMatcher == null
            || nameMatcher.Source != you
            || !ReferenceEquals(nameMatcher.Nicknames, lists.Nicknames)
            || nameMatcher.CaseSensitive != configuration.NameCaseSensitive)
        {
            nameMatcher = new NameMatcher(you, configuration.NameCaseSensitive, lists.Nicknames);
        }
        return nameMatcher;
    }

    // By reference: every edit in the settings window, and every change of character, gives a different string,
    // and comparing contents would scan it per message
    public NameMatcher CustomMatcherFor(CharacterLists lists)
    {
        if (customMatcher == null
            || !ReferenceEquals(customMatcher.Source, lists.CustomWords)
            || customMatcher.CaseSensitive != configuration.CustomWordsCaseSensitive)
        {
            customMatcher = NameMatcher.ForPhrases(lists.CustomWords, configuration.CustomWordsCaseSensitive);
        }
        return customMatcher;
    }

    private bool Listens(TriggerKind kind, ChatChannel channel) => Triggers.Listens(kind, configuration.Triggers[kind], channel);
}
