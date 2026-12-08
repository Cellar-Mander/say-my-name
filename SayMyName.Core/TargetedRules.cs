namespace SayMyName.Core;

/// <summary>
/// A chat line as the Emote, You and Target Speaks triggers see it. The plugin answers from the game;
/// the rules ask only what they need, in the order given here.
/// </summary>
public interface ITargetedLine
{
    /// <summary>Whether the player sent the line.</summary>
    bool FromYou { get; }

    string Text { get; }

    /// <summary>Whether the sender is targeting the player. Searches the nearby players, so it is asked last.</summary>
    bool SenderTargetsYou();

    /// <summary>Whether the sender is the player's current target and, with <paramref name="targetingYou"/>, targeting the player too.</summary>
    bool SenderIsYourTarget(bool targetingYou);
}

/// <summary>
/// What a line sets off. <see cref="AlertSound"/> still applies Play a sound and the quiet time,
/// and the tabs their own switch.
/// </summary>
/// <param name="Kind">Emote for a standard emote line, else You.</param>
/// <param name="Matched">The Emote or You trigger matched.</param>
/// <param name="TargetSpoke">The Target Speaks trigger matched.</param>
public readonly record struct TargetedOutcome(TriggerKind Kind, bool FromYou, bool Matched, bool TargetSpoke)
{
    /// <summary>An emote at the player: colour the tabs, and play the sound only once a tab is known to show the line.</summary>
    public bool WaitsForShown => Matched && Kind == TriggerKind.Emote;

    /// <summary>Play the sound now. Never for an emote at the player, whose sound waits for the tabs.</summary>
    public bool Sound => !WaitsForShown && ((Matched && Kind != TriggerKind.Emote) || TargetSpoke);

    /// <summary>Colour the tabs now. Target Speaks colours none: the whole line is the reason, not a word in it.</summary>
    public bool Tabs => Matched && Kind != TriggerKind.Emote;
}

/// <summary>The Emote, You and Target Speaks triggers' decision for one chat line.</summary>
public static class TargetedRules
{
    /// <summary>
    /// What <paramref name="line"/> on <paramref name="channel"/> sets off, or null when no trigger listens there.
    /// The player's own lines set off nothing.
    /// </summary>
    // Generic so a struct line isn't boxed per message; by ref so it can keep what it worked out, such as the text
    public static TargetedOutcome? Decide<TLine>(ConfigurationBase configuration, bool tabsEnabled, ChatChannel channel, ref TLine line)
        where TLine : ITargetedLine
    {
        var kind = KindFor(channel);
        var emote = kind == TriggerKind.Emote;
        var targeted = (configuration.PlaySound || tabsEnabled) && Listens(configuration, kind, channel);
        // Sound only, so nothing to do with sounds off
        var targetSpeaks = configuration.PlaySound && Listens(configuration, TriggerKind.TargetSpeaks, channel);
        if (!targeted && !targetSpeaks)
        {
            return null;
        }

        var fromYou = line.FromYou;
        // A standard emote is used on the emoter's target, so it needs no 'you' word. The game leaves the line's
        // target kind unset, so the sender's target is checked instead
        var matched = targeted && !fromYou && (emote || YouWords.IsMatch(line.Text)) && line.SenderTargetsYou();
        var targetSpoke = targetSpeaks && !fromYou && line.SenderIsYourTarget(configuration.TargetSpeaksOnlyTargetingYou);
        return new TargetedOutcome(kind, fromYou, matched, targetSpoke);
    }

    /// <summary>Which of the Emote and You triggers a line on <paramref name="channel"/> is for.</summary>
    // Emote and You listen on channels the other can't use, so the channel says which of them this is
    public static TriggerKind KindFor(ChatChannel channel) =>
        channel == ChatChannel.StandardEmote ? TriggerKind.Emote : TriggerKind.You;

    private static bool Listens(ConfigurationBase configuration, TriggerKind kind, ChatChannel channel) =>
        Triggers.Listens(kind, configuration.Triggers[kind], channel);
}
