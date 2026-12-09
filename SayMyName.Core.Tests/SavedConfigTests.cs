using Newtonsoft.Json;
using Newtonsoft.Json.Serialization;
using SayMyName.Core;

namespace SayMyName.Core.Tests;

/// <summary>
/// Loads the settings file each release saved, from SavedConfigs. Each was written by that release's
/// ConfigurationBase after changing most settings from their defaults (see save_config.py there), so it
/// holds what a user's file would.
/// </summary>
public class SavedConfigTests
{
    // Stands in for the plugin's Configuration, which the files name as their type
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1812", Justification = "Json.NET creates it, from the files' $type")]
    private sealed class PluginConfiguration : ConfigurationBase
    {
        public int Version { get; set; }
    }

    // The plugin's assembly is loaded when Dalamud reads the file; here its Configuration resolves to the stand-in
    private sealed class PluginConfigurationBinder : DefaultSerializationBinder
    {
        public override Type BindToType(string? assemblyName, string typeName) =>
            (assemblyName, typeName) == ("SayMyName", "SayMyName.Configuration")
                ? typeof(PluginConfiguration)
                : base.BindToType(assemblyName, typeName);
    }

    // Dalamud's PluginConfigurations loads plugin configs with these settings
    private static readonly JsonSerializerSettings DalamudSettings = new()
    {
        TypeNameAssemblyFormatHandling = TypeNameAssemblyFormatHandling.Simple,
        TypeNameHandling = TypeNameHandling.Objects,
        SerializationBinder = new PluginConfigurationBinder(),
    };

    /// <summary>What a release's file loads as, where releases differ.</summary>
    /// <param name="Emote">The file flips the release's Emote default, which 0.1.1.0 changed.</param>
    /// <param name="TargetSpeaks">The file flips the release's Target Speaks default, which 0.1.1.0 changed.</param>
    /// <param name="Volume">1.0.0.1 added the volume; a file from before plays at full volume, as those releases did.</param>
    /// <param name="HighlightTabs">0.1.0.0's file saved None as the tab colour, meaning no tab highlighting.</param>
    /// <param name="TabColour">The tab colour loaded; the default where None was saved.</param>
    /// <param name="ListsPerCharacter">Whether the release kept nicknames and custom words per character; earlier releases' shared lists are discarded.</param>
    public sealed record Expectation(bool Emote, bool TargetSpeaks, int Volume, bool HighlightTabs, int TabColour, bool ListsPerCharacter);

    // Every released version, pre-releases included, each with a file in SavedConfigs
    private static readonly Dictionary<string, Expectation> Expected = new()
    {
        ["0.1.0.0"] = new(Emote: false, TargetSpeaks: true, Volume: 100, HighlightTabs: false, TabColour: 576, ListsPerCharacter: false),
        ["0.1.1.0"] = new(Emote: true, TargetSpeaks: false, Volume: 100, HighlightTabs: true, TabColour: 31, ListsPerCharacter: false),
        ["1.0.0.0-rc1"] = new(Emote: true, TargetSpeaks: false, Volume: 100, HighlightTabs: true, TabColour: 31, ListsPerCharacter: false),
        ["1.0.0.1"] = new(Emote: true, TargetSpeaks: false, Volume: 40, HighlightTabs: true, TabColour: 31, ListsPerCharacter: false),
        ["2.0.0.0"] = new(Emote: true, TargetSpeaks: false, Volume: 40, HighlightTabs: true, TabColour: 31, ListsPerCharacter: true),
        ["2.0.0.1"] = new(Emote: true, TargetSpeaks: false, Volume: 40, HighlightTabs: true, TabColour: 31, ListsPerCharacter: true),
    };

    public static TheoryData<string> Releases => [.. Expected.Keys];

    private static readonly string SavedDir = Path.Combine(AppContext.BaseDirectory, "SavedConfigs");

    private static string ReadSaved(string release) => File.ReadAllText(Path.Combine(SavedDir, $"{release}.json"));

    // As the plugin does on load: deserialize as Dalamud does, then Normalize()
    private static ConfigurationBase Load(string release)
    {
        var loaded = JsonConvert.DeserializeObject<ConfigurationBase>(ReadSaved(release), DalamudSettings)!;
        loaded.Normalize();
        return loaded;
    }

    // revert-check: not revert-sensitive (checks the test's own fixtures against its table)
    [Fact]
    public void EverySavedFileHasExpectations()
    {
        var files = Directory.GetFiles(SavedDir, "*.json").Select(Path.GetFileNameWithoutExtension);

        Assert.Equal(Expected.Keys.Order(), files.Order());
    }

    // revert-check: not revert-sensitive (pins existing behaviour: loads configs saved by older releases)
    [Theory]
    [MemberData(nameof(Releases))]
    public void LoadsAsThePluginsConfiguration(string release)
    {
        Assert.IsType<PluginConfiguration>(Load(release));
    }

    // revert-check: not revert-sensitive (pins existing behaviour: loads configs saved by older releases)
    [Theory]
    [MemberData(nameof(Releases))]
    public void TriggersKeepTheSavedChoice(string release)
    {
        var loaded = Load(release);
        var expected = Expected[release];

        Assert.Equal(
            [ChatChannel.CustomEmote, ChatChannel.Yell, ChatChannel.Shout, ChatChannel.Party],
            loaded.Triggers[TriggerKind.Name].Channels.Order());
        Assert.Equal(
            [ChatChannel.Say, ChatChannel.CustomEmote, ChatChannel.Yell, ChatChannel.Shout, ChatChannel.Party],
            loaded.Triggers[TriggerKind.Custom].Channels.Order());
        Assert.Empty(loaded.Triggers[TriggerKind.You].Channels);
        Assert.True(loaded.Triggers[TriggerKind.Name].Enabled);
        Assert.True(loaded.Triggers[TriggerKind.Custom].Enabled);
        Assert.True(loaded.Triggers[TriggerKind.You].Enabled);
        Assert.Equal(expected.Emote, loaded.Triggers[TriggerKind.Emote].Enabled);
        Assert.Equal(expected.TargetSpeaks, loaded.Triggers[TriggerKind.TargetSpeaks].Enabled);
    }

    // revert-check: not revert-sensitive (pins existing behaviour: loads configs saved by older releases)
    [Theory]
    [MemberData(nameof(Releases))]
    public void OtherSettingsKeepTheSavedValues(string release)
    {
        var loaded = Load(release);
        var expected = Expected[release];

        Assert.False(loaded.NameCaseSensitive);
        Assert.True(loaded.CustomWordsCaseSensitive);
        Assert.False(loaded.TargetSpeaksOnlyTargetingYou);
        Assert.False(loaded.PlaySound);
        Assert.Equal(7, loaded.SoundEffect);
        Assert.Equal(expected.Volume, loaded.SoundVolume);
        Assert.Equal(12, loaded.CooldownSeconds);
        Assert.False(loaded.Highlight);
        Assert.Equal(45, loaded.HighlightTextColor);
        Assert.Equal(ConfigurationBase.NoColor, loaded.HighlightGlowColor);
        Assert.Equal(expected.HighlightTabs, loaded.HighlightTabs);
        Assert.Equal(expected.TabColour, loaded.TabHighlightColor);
        Assert.Equal([SettingsSection.Sound, SettingsSection.Highlight], loaded.ExpandedSections!.Order());
    }

    private const ulong Alice = 0x0040_0000_1234_5678;
    private const ulong Bob = 0x0040_0000_8765_4321;

    // revert-check: not revert-sensitive (pins existing behaviour: loads configs saved by older releases)
    [Theory]
    [MemberData(nameof(Releases))]
    public void ListsPerCharacterAreKeptAndSharedOnesDiscarded(string release)
    {
        var loaded = Load(release);

        if (Expected[release].ListsPerCharacter)
        {
            Assert.Equal([Alice, Bob], loaded.Characters.Keys.Order());
            Assert.Equal(new CharacterLists("Ro\nBig Ro", "raid\ngood morning"), loaded.ListsFor(Alice));
            Assert.Equal(new CharacterLists("Bobby", ""), loaded.ListsFor(Bob));
        }
        else
        {
            Assert.Contains("\"Nicknames\": \"Ro\\nBig Ro\"", ReadSaved(release), StringComparison.Ordinal);
            Assert.Empty(loaded.Characters);
            var saved = JsonConvert.SerializeObject(loaded, DalamudSettings);
            Assert.DoesNotContain("Big Ro", saved, StringComparison.Ordinal);
            Assert.DoesNotContain("good morning", saved, StringComparison.Ordinal);
        }
    }
}
