using SayMyName.Core;

namespace SayMyName.Core.Tests;

/// <summary>The Name and Custom triggers' rules, as docs/design.md describes them. Matching itself is in NameMatcherTests.</summary>
public class TextRulesTests
{
    private const string You = "Alice Smith";

    private sealed class Config : ConfigurationBase;

    private static Config Defaults()
    {
        var config = new Config();
        config.Normalize();
        return config;
    }

    private static (bool Name, bool Custom) Match(TextRules rules, string text, CharacterLists lists, bool fromYou = false, ChatChannel channel = ChatChannel.Say) =>
        rules.Match(rules.Listening(channel), fromYou, text, You, lists);

    [Fact]
    public void LineMatchingNameAndCustomIsOneNameAlert()
    {
        var rules = new TextRules(Defaults());

        Assert.Equal((true, false), Match(rules, "Alice, raid tonight?", new("", "raid")));
    }

    [Fact]
    public void CustomWordAloneAlertsAsCustom()
    {
        var rules = new TextRules(Defaults());

        Assert.Equal((false, true), Match(rules, "raid tonight?", new("", "raid")));
    }

    [Fact]
    public void NicknameAlertsAsName()
    {
        var rules = new TextRules(Defaults());

        Assert.Equal((true, false), Match(rules, "Big Zed's?", new("Zuzu\nBig Zed", "")));
    }

    [Fact]
    public void OwnLineAlertsNeither()
    {
        var rules = new TextRules(Defaults());

        Assert.Equal((false, false), Match(rules, "Alice, raid tonight?", new("", "raid"), fromYou: true));
    }

    [Fact]
    public void EmptyCustomListAlertsNothing()
    {
        var rules = new TextRules(Defaults());

        Assert.Equal((false, false), Match(rules, "raid tonight?", CharacterLists.Empty));
    }

    [Fact]
    public void TriggerUntickedForChannelDoesNotListenThere()
    {
        var config = Defaults();
        config.Triggers[TriggerKind.Name].Channels.Remove(ChatChannel.Say);
        var rules = new TextRules(config);

        Assert.Equal(new TextTriggers(Name: false, Custom: true), rules.Listening(ChatChannel.Say));
        Assert.True(rules.Listening(ChatChannel.Say).Any);
        Assert.Equal((false, false), Match(rules, "hi Alice", CharacterLists.Empty));
        Assert.Equal((true, false), Match(rules, "hi Alice", CharacterLists.Empty, channel: ChatChannel.Party));
    }

    [Fact]
    public void NeitherListensOnStandardEmotes()
    {
        Assert.False(new TextRules(Defaults()).Listening(ChatChannel.StandardEmote).Any);
    }

    [Fact]
    public void ChangingNameMatchCaseTakesEffectOnTheNextLine()
    {
        var config = Defaults();
        var rules = new TextRules(config);
        Assert.False(Match(rules, "hi alice", CharacterLists.Empty).Name);

        config.NameCaseSensitive = false;
        Assert.True(Match(rules, "hi alice", CharacterLists.Empty).Name);
    }

    [Fact]
    public void ChangingCustomMatchCaseTakesEffectOnTheNextLine()
    {
        var config = Defaults();
        var rules = new TextRules(config);
        var lists = new CharacterLists("", "raid");
        Assert.True(Match(rules, "RAID", lists).Custom);

        config.CustomWordsCaseSensitive = true;
        Assert.False(Match(rules, "RAID", lists).Custom);
    }

    [Fact]
    public void EditedListsTakeEffectOnTheNextLine()
    {
        var rules = new TextRules(Defaults());
        Assert.Equal((false, false), Match(rules, "Zuzu, raid?", CharacterLists.Empty));

        Assert.Equal((false, true), Match(rules, "Zuzu, raid?", new("", "raid")));
        Assert.Equal((true, false), Match(rules, "Zuzu, raid?", new("Zuzu", "raid")));
    }

    [Fact]
    public void ChangingCharacterRebuildsTheNameMatcher()
    {
        var rules = new TextRules(Defaults());
        Assert.True(rules.NameMatcherFor(You, CharacterLists.Empty).IsMatch("Alice"));

        Assert.False(rules.NameMatcherFor("Bob Jones", CharacterLists.Empty).IsMatch("Alice"));
    }

    [Fact]
    public void MatchersAreReusedWhileNothingChanges()
    {
        var rules = new TextRules(Defaults());
        var lists = new CharacterLists("Zuzu", "raid");

        Assert.Same(rules.NameMatcherFor(You, lists), rules.NameMatcherFor(You, lists));
        Assert.Same(rules.CustomMatcherFor(lists), rules.CustomMatcherFor(lists));
    }
}
