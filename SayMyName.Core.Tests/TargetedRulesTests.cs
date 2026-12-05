using SayMyName.Core;

namespace SayMyName.Core.Tests;

/// <summary>The Emote, You and Target Speaks triggers, as docs/design.md describes them.</summary>
public class TargetedRulesTests
{
    private sealed class Config : ConfigurationBase;

    // Default settings, as a fresh install has them
    private static Config Defaults()
    {
        var config = new Config();
        config.Normalize();
        return config;
    }

    private sealed class Line(string text, bool fromYou = false, bool targetsYou = false, bool isYourTarget = false) : ITargetedLine
    {
        public int TargetsYouAsked { get; private set; }
        public bool? YourTargetAskedWith { get; private set; }

        public bool FromYou => fromYou;
        public string Text => text;

        public bool SenderTargetsYou()
        {
            TargetsYouAsked++;
            return targetsYou;
        }

        public bool SenderIsYourTarget(bool targetingYou)
        {
            YourTargetAskedWith = targetingYou;
            return isYourTarget;
        }
    }

    private static TargetedOutcome? Decide(ConfigurationBase config, ChatChannel channel, Line line, bool tabsEnabled = true) =>
        TargetedRules.Decide(config, tabsEnabled, channel, ref line);

    [Theory]
    [InlineData("thank you")]
    [InlineData("is this yours?")]
    [InlineData("thank youuu")]
    [InlineData("y'all")]
    [InlineData("thee")]
    public void YouWordFromSenderTargetingYouSoundsAndColoursTabs(string text)
    {
        var outcome = Decide(Defaults(), ChatChannel.Say, new Line(text, targetsYou: true))!.Value;

        Assert.True(outcome.Matched);
        Assert.True(outcome.Sound);
        Assert.True(outcome.Tabs);
        Assert.False(outcome.WaitsForShown);
    }

    [Fact]
    public void CustomEmoteWithYouWordCountsUnderYou()
    {
        var outcome = Decide(Defaults(), ChatChannel.CustomEmote, new Line("waves at you", targetsYou: true))!.Value;

        Assert.Equal(TriggerKind.You, outcome.Kind);
        Assert.True(outcome.Sound);
    }

    [Fact]
    public void LineWithoutYouWordDoesNothingAndDoesNotSearchPlayers()
    {
        var line = new Line("hello", targetsYou: true);

        var outcome = Decide(Defaults(), ChatChannel.Say, line)!.Value;

        Assert.False(outcome.Sound || outcome.Tabs || outcome.WaitsForShown);
        Assert.Equal(0, line.TargetsYouAsked);
    }

    [Fact]
    public void YouWordFromSenderNotTargetingYouDoesNothing()
    {
        var outcome = Decide(Defaults(), ChatChannel.Say, new Line("thank you"))!.Value;

        Assert.False(outcome.Sound || outcome.Tabs);
    }

    [Fact]
    public void OwnLineDoesNothingAndAsksNothingOfTheGame()
    {
        var line = new Line("thank you", fromYou: true, targetsYou: true, isYourTarget: true);

        var outcome = Decide(Defaults(), ChatChannel.Say, line)!.Value;

        Assert.False(outcome.Sound || outcome.Tabs);
        Assert.Equal(0, line.TargetsYouAsked);
        Assert.Null(line.YourTargetAskedWith);
    }

    [Fact]
    public void YouListensOnAllianceOnlyOnceTicked()
    {
        var config = Defaults();
        config.Triggers[TriggerKind.TargetSpeaks].Enabled = false;

        Assert.Null(Decide(config, ChatChannel.Alliance, new Line("thank you", targetsYou: true)));

        config.Triggers[TriggerKind.You].Channels.Add(ChatChannel.Alliance);
        Assert.True(Decide(config, ChatChannel.Alliance, new Line("thank you", targetsYou: true))!.Value.Sound);
    }

    [Fact]
    public void EmoteTriggerIsOffByDefault()
    {
        Assert.Null(Decide(Defaults(), ChatChannel.StandardEmote, new Line("A Friend pets you.", targetsYou: true)));
    }

    [Theory]
    [InlineData("A Friend pets you.")]
    // Japanese emote lines have no 'you' word
    [InlineData("A Friendはあなたをなでた。")]
    public void EmoteAtYouWaitsForTheTabsBeforeSounding(string text)
    {
        var config = Defaults();
        config.Triggers[TriggerKind.Emote].Enabled = true;

        var outcome = Decide(config, ChatChannel.StandardEmote, new Line(text, targetsYou: true))!.Value;

        Assert.Equal(TriggerKind.Emote, outcome.Kind);
        Assert.True(outcome.WaitsForShown);
        Assert.False(outcome.Sound);
        Assert.False(outcome.Tabs);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void EmoteAtSomeoneElseOrYourOwnDoesNothing(bool fromYou, bool targetsYou)
    {
        var config = Defaults();
        config.Triggers[TriggerKind.Emote].Enabled = true;

        var outcome = Decide(config, ChatChannel.StandardEmote, new Line("A Friend pets you.", fromYou, targetsYou))!.Value;

        Assert.False(outcome.WaitsForShown || outcome.Sound || outcome.Tabs);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TargetSpeakingPlaysOnlyTheSoundAndAsksPerTheOption(bool onlyTargetingYou)
    {
        var config = Defaults();
        config.TargetSpeaksOnlyTargetingYou = onlyTargetingYou;
        var line = new Line("hello", isYourTarget: true);

        var outcome = Decide(config, ChatChannel.FreeCompany, line)!.Value;

        Assert.True(outcome.TargetSpoke);
        Assert.True(outcome.Sound);
        Assert.False(outcome.Tabs);
        Assert.Equal(onlyTargetingYou, line.YourTargetAskedWith);
    }

    [Fact]
    public void LineFromSomeoneOtherThanTheTargetDoesNothing()
    {
        var outcome = Decide(Defaults(), ChatChannel.FreeCompany, new Line("hello"))!.Value;

        Assert.False(outcome.Sound);
    }

    [Fact]
    public void TargetSpeaksDoesNotListenOnStandardEmotes()
    {
        var config = Defaults();
        var line = new Line("A Friend pets you.", isYourTarget: true);

        Assert.Null(Decide(config, ChatChannel.StandardEmote, line));
        Assert.Null(line.YourTargetAskedWith);
    }

    [Fact]
    public void WithSoundsOffTargetSpeaksIsNotCheckedButYouStillColoursTabs()
    {
        var config = Defaults();
        config.PlaySound = false;
        var line = new Line("thank you", targetsYou: true, isYourTarget: true);

        var outcome = Decide(config, ChatChannel.Say, line)!.Value;

        Assert.False(outcome.TargetSpoke);
        Assert.Null(line.YourTargetAskedWith);
        Assert.True(outcome.Tabs);
    }

    [Fact]
    public void WithSoundsAndTabsOffNothingListens()
    {
        var config = Defaults();
        config.PlaySound = false;
        config.Triggers[TriggerKind.Emote].Enabled = true;

        Assert.Null(Decide(config, ChatChannel.Say, new Line("thank you", targetsYou: true), tabsEnabled: false));
        Assert.Null(Decide(config, ChatChannel.StandardEmote, new Line("A Friend pets you.", targetsYou: true), tabsEnabled: false));
    }

    [Fact]
    public void EmoteAtYouNeverSoundsBeforeTheTabsEvenIfTargetSpoke()
    {
        // Target Speaks doesn't listen on standard emotes, so Decide can't produce this; the outcome still holds the sound back
        var outcome = new TargetedOutcome(TriggerKind.Emote, FromYou: false, Matched: true, TargetSpoke: true);

        Assert.True(outcome.WaitsForShown);
        Assert.False(outcome.Sound);
    }

    [Fact]
    public void YouAndTargetSpeaksTogetherAreOneSound()
    {
        var outcome = Decide(Defaults(), ChatChannel.Say, new Line("thank you", targetsYou: true, isYourTarget: true))!.Value;

        Assert.True(outcome.Matched && outcome.TargetSpoke);
        Assert.True(outcome.Sound);
        Assert.True(outcome.Tabs);
    }
}
