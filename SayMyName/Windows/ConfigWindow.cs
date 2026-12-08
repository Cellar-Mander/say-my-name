using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Interface;
using Dalamud.Interface.Components;
using Dalamud.Interface.ImGuiSeStringRenderer;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using Lumina.Excel.Sheets;
using SayMyName.Core;

namespace SayMyName.Windows;

public class ConfigWindow : Window, IDisposable
{
    // Rows, channels shared by the most triggers first so the full rows sit together
    private static readonly IReadOnlyList<ChatChannel> Channels = Triggers.ChannelsByUsage;
    private static readonly IReadOnlyList<TriggerKind> Columns = Triggers.WithChannelChoice;

    // ImGui's default (0.6) is easy to miss on a disabled trigger's column
    private const float DisabledTriggerAlpha = 0.3f;

    private readonly Configuration configuration;
    private readonly AlertSound alertSound;
    private readonly ChatHighlighter highlighter;
    private readonly EntryListEditor nicknameEditor;
    private readonly EntryListEditor customWordEditor;

    // Dragging a slider changes its value every frame; save once it has settled
    private const long SaveDelayMs = 500;
    private readonly SaveDebouncer saveDebouncer = new(SaveDelayMs);

    // ImGui IDs and labels built once rather than every frame
    private readonly string[] triggerLabels = new string[Triggers.All.Count];
    private readonly string[] columnHeaders = new string[Columns.Count];
    private readonly string[] channelLabels = new string[Channels.Count];
    private static readonly string[] SoundLabels =
        [.. Enumerable.Range(Configuration.MinSoundEffect, Configuration.MaxSoundEffect - Configuration.MinSoundEffect + 1).Select(n => $"<se.{n}>")];
    private readonly string?[,] channelCheckboxIds = new string?[Columns.Count, Channels.Count];
    private const string EmoteHint =
        "Only works when a chat tab shows standard emotes; emotes used without a log message (motion only) never alert";

    // The UIColor sheet (about 200 rows), shown in the game's theme (see GameTheme)
    private readonly List<UIColor> sheetColors = [];
    private readonly Dictionary<ushort, Vector4> colors = [];
    private List<List<ushort>> palette = [];
    private uint? paletteTheme;

    // The preview: a sample line run through the chat highlighter, encoded again only when an input changes
    private const string PreviewFallbackName = "Rose";
    private const string PreviewBefore = "Hey ";
    private const string PreviewMiddle = ", thank ";
    private const string PreviewYou = "you";
    private const string PreviewAfter = "!";
    private (string You, ushort Text, ushort Glow)? previewInputs;
    private byte[] previewBytes = [];
    private static readonly PickerIds TextPicker = new("Text", "highlightText");
    private static readonly PickerIds GlowPicker = new("Glow", "highlightGlow");
    private static readonly PickerIds TabPicker = new("Tab name", "highlightTab");

    private sealed record PickerIds(string Label, string Id)
    {
        public string Swatch { get; } = $"###{Id}-swatch";
        public string None { get; } = $"None##{Id}-swatch";
        public string Popup { get; } = $"##{Id}-popup";
    }

    public ConfigWindow(Plugin plugin) : base("Say My Name Settings###SayMyNameSettings")
    {
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(480, 360),
            MaximumSize = new Vector2(float.MaxValue, float.MaxValue),
        };
        Size = new Vector2(560, 620);
        SizeCondition = ImGuiCond.FirstUseEver;

        configuration = plugin.Configuration;
        alertSound = plugin.AlertSound;
        highlighter = plugin.Highlighter;
        // Each character has its own lists, so there are none to edit until one is logged in
        nicknameEditor = new EntryListEditor("nicknames", "Log in to a character to edit its nicknames.", configuration.Save);
        customWordEditor = new EntryListEditor("customWords", "Log in to a character to edit its custom words and phrases.", configuration.Save);

        for (var t = 0; t < Triggers.All.Count; t++)
        {
            triggerLabels[t] = TriggerLabel(Triggers.All[t]);
        }

        for (var t = 0; t < Columns.Count; t++)
        {
            var kind = Columns[t];
            columnHeaders[t] = ColumnHeader(kind);
            var allowed = Triggers.AllowedChannels(kind);
            for (var c = 0; c < Channels.Count; c++)
            {
                if (allowed.Contains(Channels[c]))
                {
                    channelCheckboxIds[t, c] = $"##{kind}-{Channels[c]}";
                }
            }
        }

        for (var c = 0; c < Channels.Count; c++)
        {
            channelLabels[c] = ChannelLabel(Channels[c]);
        }

        foreach (var row in Plugin.DataManager.GetExcelSheet<UIColor>())
        {
            if (row.RowId <= ushort.MaxValue)
            {
                sheetColors.Add(row);
            }
        }
    }

    // Rebuilds the swatches when the game's theme changes (and on first draw)
    private void UpdatePalette()
    {
        var theme = GameTheme.Current();
        if (theme == paletteTheme)
        {
            return;
        }

        paletteTheme = theme;
        colors.Clear();
        foreach (var row in sheetColors)
        {
            colors[(ushort)row.RowId] = ToVector(GameTheme.Color(row, theme));
        }
        palette = ColorPalette.Arrange(sheetColors.Select(row => ((ushort)row.RowId, GameTheme.Color(row, theme))));
    }

    // UIColor stores 0xRRGGBBAA
    private static Vector4 ToVector(uint rgba) =>
        new((rgba >> 24) / 255f, ((rgba >> 16) & 0xFF) / 255f, ((rgba >> 8) & 0xFF) / 255f, (rgba & 0xFF) / 255f);

    // The plugin can unload with the window open, before a slider's change has settled
    public void Dispose()
    {
        if (saveDebouncer.Flush())
        {
            configuration.Save();
        }
    }

    // Nicknames and custom words save when their box loses focus, which closing the window mid-edit skips;
    // this save also covers a slider change still waiting to settle
    public override void OnClose()
    {
        saveDebouncer.Flush();
        var character = Plugin.PlayerState.ContentId;
        var lists = configuration.ListsFor(character);
        if (nicknameEditor.DropBlanks(lists.Nicknames, character) is { } nicknames)
        {
            lists = lists with { Nicknames = nicknames };
        }
        if (customWordEditor.DropBlanks(lists.CustomWords, character) is { } words)
        {
            lists = lists with { CustomWords = words };
        }
        configuration.SetListsFor(character, lists);
        configuration.Save();
    }

    public override void Draw()
    {
        if (DrawSectionHeader(SettingsSection.Triggers, "Alert Triggers###Triggers"))
        {
            DrawTriggerOptions();
        }

        if (DrawSectionHeader(SettingsSection.Sound, "Sound###Sound"))
        {
            DrawSoundOptions();
        }

        if (DrawSectionHeader(SettingsSection.Highlight, "Highlight###Highlight"))
        {
            DrawHighlightOptions();
        }

        // Last, as its table scrolls in whatever height the window has left
        if (DrawSectionHeader(SettingsSection.Channels, "Chat Channels###Channels"))
        {
            DrawChannelTable();
        }

        if (saveDebouncer.ShouldSave(Environment.TickCount64))
        {
            configuration.Save();
        }
    }

    /// <summary>Draws a section's collapsing header, open or closed as saved, and saves it when toggled.</summary>
    private bool DrawSectionHeader(SettingsSection section, string label)
    {
        var expanded = configuration.ExpandedSections!; // set by Normalize() on load
        var wasOpen = expanded.Contains(section);
        ImGui.SetNextItemOpen(wasOpen, ImGuiCond.Always);
        var open = ImGui.CollapsingHeader(label);
        if (open != wasOpen)
        {
            if (open)
            {
                expanded.Add(section);
            }
            else
            {
                expanded.Remove(section);
            }
            configuration.Save();
        }
        return open;
    }

    private void DrawTriggerOptions()
    {
        for (var t = 0; t < Triggers.All.Count; t++)
        {
            var settings = configuration.Triggers[Triggers.All[t]];
            var enabled = settings.Enabled;
            if (ImGui.Checkbox(triggerLabels[t], ref enabled))
            {
                settings.Enabled = enabled;
                configuration.Save();
            }

            switch (Triggers.All[t])
            {
                case TriggerKind.Emote:
                    // Alerts come from chat, so say so before someone wonders why an emote they saw stayed silent
                    ImGui.SameLine();
                    ImGuiComponents.HelpMarker(EmoteHint);
                    break;
                case TriggerKind.Name:
                    DrawNameOptions(settings.Enabled);
                    break;
                case TriggerKind.Custom:
                    DrawCustomOptions(settings.Enabled);
                    break;
                case TriggerKind.TargetSpeaks:
                    DrawTargetSpeaksOptions(settings.Enabled);
                    break;
            }
        }
    }

    private void DrawChannelTable()
    {
        ImGui.TextUnformatted("Listen on these channels:");

        using var table = ImRaii.Table("##channels", 1 + Columns.Count,
            ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerV | ImGuiTableFlags.ScrollY | ImGuiTableFlags.SizingFixedFit | ImGuiTableFlags.PadOuterX);
        if (!table.Success)
        {
            return;
        }

        using var dimmed = ImRaii.PushStyle(ImGuiStyleVar.DisabledAlpha, DisabledTriggerAlpha);

        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableSetupColumn("Channel", ImGuiTableColumnFlags.WidthStretch);
        foreach (var header in columnHeaders)
        {
            ImGui.TableSetupColumn(header);
        }

        // Header row drawn by hand so a disabled trigger's header is dimmed with its column.
        // TableHeader (not plain text) so the columns fit their headers; its hover and click
        // colours are cleared because the headers do nothing when clicked
        ImGui.TableNextRow(ImGuiTableRowFlags.Headers);
        using (ImRaii.PushColor(ImGuiCol.HeaderHovered, 0u).Push(ImGuiCol.HeaderActive, 0u))
        {
            ImGui.TableNextColumn();
            ImGui.TableHeader("Channel");
            for (var t = 0; t < Columns.Count; t++)
            {
                ImGui.TableNextColumn();
                using (ImRaii.Disabled(!configuration.Triggers[Columns[t]].Enabled))
                {
                    ImGui.TableHeader(columnHeaders[t]);
                }
            }
        }

        for (var c = 0; c < Channels.Count; c++)
        {
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted(channelLabels[c]);

            for (var t = 0; t < Columns.Count; t++)
            {
                ImGui.TableNextColumn();
                var id = channelCheckboxIds[t, c];
                if (id == null)
                {
                    continue;
                }

                var settings = configuration.Triggers[Columns[t]];
                var on = settings.Channels.Contains(Channels[c]);
                using (ImRaii.Disabled(!settings.Enabled))
                {
                    if (ImGui.Checkbox(id, ref on))
                    {
                        if (on)
                        {
                            settings.Channels.Add(Channels[c]);
                        }
                        else
                        {
                            settings.Channels.Remove(Channels[c]);
                        }
                        configuration.Save();
                    }
                }
            }
        }
    }

    private void DrawNameOptions(bool enabled)
    {
        using var indent = ImRaii.PushIndent();
        using var disabled = ImRaii.Disabled(!enabled);
        Checkbox("Match case (Rose, but not \"a rose\")", configuration.NameCaseSensitive, static (c, v) => c.NameCaseSensitive = v);

        var character = Plugin.PlayerState.ContentId;
        var lists = configuration.ListsFor(character);
        if (nicknameEditor.Draw("Nicknames, matched like your name", lists.Nicknames, character) is { } nicknames)
        {
            configuration.SetListsFor(character, lists with { Nicknames = nicknames });
        }
    }

    private static readonly string[] TargetSpeaksLabels = ["Every message they send", "Only messages sent while targeting you"];

    private void DrawTargetSpeaksOptions(bool enabled)
    {
        using var indent = ImRaii.PushIndent();
        using var disabled = ImRaii.Disabled(!enabled);
        var onlyTargetingYou = configuration.TargetSpeaksOnlyTargetingYou;
        ImGui.SetNextItemWidth(ImGuiHelpers.GlobalScale * 280f);
        using var combo = ImRaii.Combo("##targetSpeaks", TargetSpeaksLabels[onlyTargetingYou ? 1 : 0]);
        if (!combo.Success)
        {
            return;
        }
        for (var i = 0; i < TargetSpeaksLabels.Length; i++)
        {
            if (ImGui.Selectable(TargetSpeaksLabels[i], (i == 1) == onlyTargetingYou))
            {
                configuration.TargetSpeaksOnlyTargetingYou = i == 1;
                configuration.Save();
            }
        }
    }

    private void DrawCustomOptions(bool enabled)
    {
        using var indent = ImRaii.PushIndent();
        using var disabled = ImRaii.Disabled(!enabled);
        Checkbox("Match case##customCase", configuration.CustomWordsCaseSensitive, static (c, v) => c.CustomWordsCaseSensitive = v);

        var character = Plugin.PlayerState.ContentId;
        var lists = configuration.ListsFor(character);
        if (customWordEditor.Draw("Custom words and phrases", lists.CustomWords, character) is { } words)
        {
            configuration.SetListsFor(character, lists with { CustomWords = words });
        }
    }

    private void DrawSoundOptions()
    {
        var playSound = Checkbox("Play a sound", configuration.PlaySound, static (c, v) => c.PlaySound = v);

        using var indent = ImRaii.PushIndent();
        using var disabled = ImRaii.Disabled(!playSound);
        ImGui.SetNextItemWidth(ImGuiHelpers.GlobalScale * 160f);
        using (var combo = ImRaii.Combo("Sound##sound", SoundLabels[configuration.SoundEffect - Configuration.MinSoundEffect]))
        {
            if (combo.Success)
            {
                for (var i = 0; i < SoundLabels.Length; i++)
                {
                    var soundEffect = Configuration.MinSoundEffect + i;
                    if (ImGui.Selectable(SoundLabels[i], soundEffect == configuration.SoundEffect))
                    {
                        configuration.SoundEffect = soundEffect;
                        configuration.Save();
                    }
                }
            }
        }

        ImGui.SameLine();
        using (ImRaii.Disabled(!alertSound.CanTest))
        {
            if (ImGui.Button("Test"))
            {
                alertSound.Test();
            }
        }

        ImGui.SetNextItemWidth(ImGuiHelpers.GlobalScale * 160f);
        var volume = configuration.SoundVolume;
        if (ImGui.SliderInt("Volume##volume", ref volume, Configuration.MinSoundVolume, Configuration.MaxSoundVolume, "%d%%",
                ImGuiSliderFlags.AlwaysClamp))
        {
            configuration.SoundVolume = volume;
            saveDebouncer.Changed(Environment.TickCount64);
        }
        ImGui.SameLine();
        ImGuiComponents.HelpMarker("Plays on the game's System Sounds channel: 100% is your System Sounds volume");

        ImGui.SetNextItemWidth(ImGuiHelpers.GlobalScale * 160f);
        var cooldown = configuration.CooldownSeconds;
        if (ImGui.SliderInt("Quiet time between sounds##cooldown", ref cooldown, 0, Configuration.MaxCooldownSeconds, "%d s",
                ImGuiSliderFlags.AlwaysClamp))
        {
            configuration.CooldownSeconds = cooldown;
            saveDebouncer.Changed(Environment.TickCount64);
        }
    }

    private void DrawHighlightOptions()
    {
        var highlight = Checkbox("Colour the words that set off an alert in chat", configuration.Highlight, static (c, v) => c.Highlight = v);
        ImGui.SameLine();
        ImGuiComponents.HelpMarker("Your name and nicknames, custom words, and 'you' words from someone targeting you");

        UpdatePalette();
        using (ImRaii.PushIndent())
        using (ImRaii.Disabled(!highlight))
        {
            var textColor = configuration.HighlightTextColor;
            if (DrawColorPicker(TextPicker, ref textColor))
            {
                configuration.HighlightTextColor = textColor;
                configuration.Save();
            }

            ImGui.SameLine();
            var glowColor = configuration.HighlightGlowColor;
            if (DrawColorPicker(GlowPicker, ref glowColor))
            {
                configuration.HighlightGlowColor = glowColor;
                configuration.Save();
            }

            ImGui.SameLine(0, ImGui.GetStyle().ItemSpacing.X * 3);
            DrawHighlightPreview();
        }

        var highlightTabs = Checkbox("Colour the chat tabs an alert arrives in, until opened", configuration.HighlightTabs,
            static (c, v) => c.HighlightTabs = v);

        using var indent = ImRaii.PushIndent();
        using var disabled = ImRaii.Disabled(!highlightTabs);
        var tabColor = configuration.TabHighlightColor;
        if (DrawColorPicker(TabPicker, ref tabColor, allowNone: false))
        {
            configuration.TabHighlightColor = tabColor;
            configuration.Save();
        }
    }

    /// <summary>
    /// A sample chat line with your first name and "you" highlighted by the same code as chat, drawn by
    /// Dalamud's SeString renderer, which draws colours and glow as the game does.
    /// </summary>
    private void DrawHighlightPreview()
    {
        var inputs = (Plugin.PlayerState.CharacterName, configuration.HighlightTextColor, configuration.HighlightGlowColor);
        if (inputs != previewInputs)
        {
            previewInputs = inputs;
            var name = inputs.CharacterName.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? PreviewFallbackName;
            var line = new SeStringBuilder().AddText(PreviewBefore + name + PreviewMiddle + PreviewYou + PreviewAfter).Build();
            highlighter.Begin(line);
            highlighter.Matches.Add((PreviewBefore.Length, name.Length));
            // As chat colours it from a sender targeting you
            highlighter.Matches.Add((PreviewBefore.Length + name.Length + PreviewMiddle.Length, PreviewYou.Length));
            previewBytes = highlighter.Highlight(line).Encode();
        }

        ImGui.AlignTextToFramePadding();
        // Opacity left to ImGui's, so the line dims with the rest when highlighting is off
        ImGuiHelpers.SeStringWrapped(previewBytes, new SeStringDrawParams());
    }

    /// <summary>A swatch that opens a grid of the palette's colours, plus None if allowed. True when one is picked.</summary>
    private bool DrawColorPicker(PickerIds ids, ref ushort key, bool allowNone = true)
    {
        var swatch = new Vector2(ImGui.GetFrameHeight());
        if (key != Configuration.NoColor && colors.TryGetValue(key, out var current))
        {
            // Same tooltip as the palette's swatches (the row number and colour), hidden while the palette is open
            var flags = ImGui.IsPopupOpen(ids.Popup) ? ImGuiColorEditFlags.NoTooltip : ImGuiColorEditFlags.None;
            if (ImGui.ColorButton($"{key}{ids.Swatch}", current, flags, swatch))
            {
                ImGui.OpenPopup(ids.Popup);
            }
        }
        else if (ImGui.Button(ids.None))
        {
            ImGui.OpenPopup(ids.Popup);
        }
        ImGui.SameLine(0, ImGui.GetStyle().ItemInnerSpacing.X);
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted(ids.Label);

        using var popup = ImRaii.Popup(ids.Popup);
        if (!popup.Success)
        {
            return false;
        }

        var picked = false;
        if (allowNone && ImGui.Selectable("None", key == Configuration.NoColor))
        {
            key = Configuration.NoColor;
            picked = true;
        }

        // Drawn row by row across the columns; a short column leaves a gap at its foot
        for (var y = 0; y < ColorPalette.ColumnHeight; y++)
        {
            for (var x = 0; x < palette.Count; x++)
            {
                if (x > 0)
                {
                    ImGui.SameLine();
                }

                var column = palette[x];
                if (y >= column.Count)
                {
                    ImGui.Dummy(swatch);
                    continue;
                }

                var row = column[y];
                // Interpolated only while the popup is open; the row number is the tooltip
                if (ImGui.ColorButton($"{row}##{ids.Id}", colors[row], ImGuiColorEditFlags.None, swatch))
                {
                    key = row;
                    picked = true;
                    ImGui.CloseCurrentPopup();
                }
            }
        }
        return picked;
    }

    // A checkbox for a setting, saved when toggled; returns the setting after this frame. A static lambda for set, so nothing allocates per frame
    private bool Checkbox(string label, bool value, Action<Configuration, bool> set)
    {
        if (ImGui.Checkbox(label, ref value))
        {
            set(configuration, value);
            configuration.Save();
        }
        return value;
    }

    private static string TriggerLabel(TriggerKind kind) => kind switch
    {
        TriggerKind.Name => "Another player says your name or a nickname",
        TriggerKind.Custom => "Someone says one of your custom words or phrases",
        TriggerKind.Emote => "Someone uses an emote on you",
        TriggerKind.You => "Someone targeting you uses a 'you' word",
        TriggerKind.TargetSpeaks => "Your current target speaks on any channel",
        _ => kind.ToString(),
    };

    private static string ColumnHeader(TriggerKind kind) => kind switch
    {
        TriggerKind.Name => "Name",
        TriggerKind.Custom => "Custom",
        TriggerKind.You => "You",
        _ => kind.ToString(),
    };

    private static string ChannelLabel(ChatChannel channel) => channel switch
    {
        ChatChannel.FreeCompany => "Free Company",
        ChatChannel.NoviceNetwork => "Novice Network",
        >= ChatChannel.Linkshell1 and <= ChatChannel.Linkshell8 => $"Linkshell {channel - ChatChannel.Linkshell1 + 1}",
        >= ChatChannel.CrossLinkshell1 and <= ChatChannel.CrossLinkshell8 => $"Cross-world Linkshell {channel - ChatChannel.CrossLinkshell1 + 1}",
        ChatChannel.CustomEmote => "Custom emotes",
        _ => channel.ToString(),
    };
}
