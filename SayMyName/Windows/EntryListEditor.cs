using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Components;
using Dalamud.Interface.Utility.Raii;
using SayMyName.Core;

namespace SayMyName.Windows;

/// <summary>
/// Edits the logged-in character's nicknames or custom words list as a row per entry, holding the list to
/// <see cref="ConfigurationBase.MaxListEntries"/> and each entry to <see cref="ConfigurationBase.MaxEntryLength"/>.
/// A list over either cap (hand-edited settings) keeps its entries until the player removes or edits them.
/// Each character has its own lists, so with none logged in it shows <c>loggedOut</c> instead.
/// </summary>
internal sealed class EntryListEditor(string id, string loggedOut, Action save)
{
    // Rows shown before the list scrolls, so a full list doesn't push the channel table off the window
    private const int VisibleRows = 4;
    // A UTF-16 character takes at most 3 bytes of UTF-8, so the buffer never cuts below MaxEntryLength characters
    private const int EntryBufferBytes = Configuration.MaxEntryLength * 3;

    private const FontAwesomeIcon RemoveIcon = FontAwesomeIcon.Times;
    private static readonly string CapsTooltip =
        $"Up to {Configuration.MaxListEntries} entries, each up to {Configuration.MaxEntryLength} characters";

    private string? source;
    // The character whose list the rows hold: two characters' lists can be the same string, such as both empty
    private ulong owner;
    private List<string> entries = [];
    private int focusRow = -1;
    private string? countLabel;
    private int countLabelFor = -1;

    /// <summary>Draws the list under its label; returns the edited list when it changed, else null.</summary>
    /// <param name="character">The logged-in character's content ID; 0 when none is.</param>
    public string? Draw(string label, string saved, ulong character)
    {
        if (character == 0)
        {
            ImGui.TextDisabled(loggedOut);
            return null;
        }

        // Rebuilt only when the list changed elsewhere (loaded, self-test, another character), so a just-added blank row stays
        if (IsStale(saved, character))
        {
            entries = EntryList.Split(saved);
            source = saved;
            owner = character;
        }

        if (countLabelFor != entries.Count)
        {
            countLabel = $"{label} ({entries.Count}/{Configuration.MaxListEntries}):";
            countLabelFor = entries.Count;
        }
        ImGui.TextUnformatted(countLabel);

        using var pushedId = ImRaii.PushId(id);
        var changed = false;
        // Removing saves at once; typing saves when the entry loses focus
        var saveNow = false;
        var removeRow = -1;
        if (entries.Count > 0)
        {
            var rowHeight = ImGui.GetFrameHeightWithSpacing();
            using var child = ImRaii.Child("##rows", new Vector2(-1, Math.Min(entries.Count, VisibleRows) * rowHeight));
            // The icon font is wider than the frame is high, so measure the button rather than assume it square
            float removeWidth;
            using (ImRaii.PushFont(UiBuilder.IconFont))
            {
                removeWidth = ImGui.CalcTextSize(RemoveIcon.ToIconString()).X;
            }
            removeWidth += ImGui.GetStyle().FramePadding.X * 2 + ImGui.GetStyle().ItemSpacing.X;
            for (var i = 0; i < entries.Count; i++)
            {
                using var rowId = ImRaii.PushId(i);
                if (i == focusRow)
                {
                    ImGui.SetKeyboardFocusHere();
                    ImGui.SetScrollHereY(1f);
                    focusRow = -1;
                }
                var entry = entries[i];
                ImGui.SetNextItemWidth(-removeWidth);
                if (ImGui.InputText("##entry", ref entry, EntryBufferBytes, ImGuiInputTextFlags.CallbackEdit, CapEntryLength))
                {
                    entries[i] = entry;
                    changed = true;
                }
                // Saved once editing ends rather than on every keystroke
                if (ImGui.IsItemDeactivatedAfterEdit())
                {
                    save();
                }
                ImGui.SameLine();
                if (ImGuiComponents.IconButton(RemoveIcon))
                {
                    removeRow = i;
                }
            }
        }

        if (removeRow >= 0)
        {
            entries.RemoveAt(removeRow);
            changed = saveNow = true;
        }

        // Blank entries stay until the window closes, but only one at a time can wait at the end
        var lastBlank = entries.Count > 0 && string.IsNullOrWhiteSpace(entries[^1]);
        using (ImRaii.Disabled(lastBlank || entries.Count >= Configuration.MaxListEntries))
        {
            if (ImGui.Button("Add"))
            {
                entries.Add("");
                focusRow = entries.Count - 1;
                changed = true;
            }
        }
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
        {
            ImGui.SetTooltip(lastBlank ? "Fill in the empty entry first" : CapsTooltip);
        }

        if (!changed)
        {
            return null;
        }
        source = EntryList.Join(entries);
        if (saveNow)
        {
            save();
        }
        return source;
    }

    /// <summary>Drops blank entries, as the window closes; returns the list without them when there were any, else null.</summary>
    public string? DropBlanks(string saved, ulong character)
    {
        // Entries from before the list changed elsewhere (self-test, another character) are stale; Split drops blanks on load anyway
        if (IsStale(saved, character) || entries.RemoveAll(string.IsNullOrWhiteSpace) == 0)
        {
            return null;
        }
        return source = EntryList.Join(entries);
    }

    // Whether the rows were built from a list other than this character's saved one
    private bool IsStale(string saved, ulong character) => !ReferenceEquals(source, saved) || owner != character;

    // Cuts an edit, typed or pasted, back to MaxEntryLength characters
    private static int CapEntryLength(ImGuiInputTextCallbackDataPtr data)
    {
        var keep = EntryList.Utf8PrefixLength(data.BufTextSpan, Configuration.MaxEntryLength);
        if (keep < data.BufTextLen)
        {
            data.DeleteChars(keep, data.BufTextLen - keep);
        }
        return 0;
    }
}
