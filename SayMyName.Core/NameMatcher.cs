using System.Runtime.CompilerServices;

namespace SayMyName.Core;

/// <summary>
/// Finds a character's first or last name or a nickname, or one of a list of custom words and phrases, in chat
/// text as a whole word. Apostrophes and hyphens between letters join a word (Y'shtola, Mary-Jane), except a trailing
/// possessive 's, so "Rin's" mentions Rin but "Rin'ka" and "Mary-Rin" do not.
/// Names and nicknames also match stretched (Riiin, Rinnn), spelled out (R-I-N, r i n, R-R-I-N) or stuttered (R-Rin);
/// custom phrases match only as written.
/// A run of whitespace in chat text matches the single space between the words of a nickname or phrase.
/// Japanese text has no spaces, so kana and kanji never join a word: "Aliceさん" mentions Alice.
/// </summary>
public sealed class NameMatcher
{
    private const char CurlyApostrophe = '’';

    private readonly string[] parts;
    private readonly StringComparison comparison;
    // Per part, its letter runs for stretched matching; null when the matcher only matches as written
    private readonly (int Start, int Length)[][]? runs;
    // Characters read so far, roughly, so a test can check the work grows linearly; never reset
    private long steps;

    /// <summary>The name or phrase list this matcher was built from.</summary>
    public string Source { get; }
    /// <summary>The nickname list this matcher was built from; empty for a phrase matcher.</summary>
    public string Nicknames { get; }
    public bool CaseSensitive { get; }
    /// <summary>
    /// Roughly the characters read by matching so far, for checking how the work scales. Only loops that call
    /// <see cref="CountSteps"/> are counted. Not thread-safe: a matcher shared between threads, such as
    /// the one in <see cref="YouWords"/>, may lose counts.
    /// </summary>
    internal long Steps => steps;

    /// <param name="fullName">The character name, e.g. "Alice Smith". Empty matches nothing.</param>
    /// <param name="caseSensitive">
    /// Match the name only as written (title case), so a name like Rose doesn't fire on "a rose".
    /// </param>
    /// <param name="nicknames">
    /// Nicknames, one per line, each matched as a whole like a name part: "Big Al" matches "Big Aaal's"
    /// but not "Big" alone. Blank lines are skipped.
    /// </param>
    public NameMatcher(string fullName, bool caseSensitive, string nicknames = "")
        : this(fullName,
            fullName.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Concat(Lines(nicknames)).Distinct(),
            caseSensitive, elongated: true, nicknames)
    {
    }

    // A default, not a "" argument from ForPhrases: Stryker doesn't mutate default values
    private NameMatcher(string source, IEnumerable<string> parts, bool caseSensitive, bool elongated, string nicknames = "")
    {
        Source = source;
        Nicknames = nicknames;
        CaseSensitive = caseSensitive;
        this.parts = [.. parts.Select(p => p.Replace(CurlyApostrophe, '\''))];
        comparison = caseSensitive ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        runs = elongated ? [.. this.parts.Select(Runs)] : null;
    }

    /// <summary>
    /// Matches any of the words or phrases, one per line, each as a whole: "good morning" matches
    /// "Good morning!" but not "good" alone. Runs of whitespace inside a phrase, in the list or in chat text,
    /// count as one space; blank lines are skipped.
    /// </summary>
    public static NameMatcher ForPhrases(string lines, bool caseSensitive) =>
        new(lines, Lines(lines).Distinct(), caseSensitive, elongated: false);

    // One entry per non-blank line, with runs of spaces inside it made one
    private static IEnumerable<string> Lines(string lines) =>
        lines.Split('\n')
            .Select(line => string.Join(' ', line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)))
            .Where(phrase => phrase.Length > 0);

    public bool IsMatch(ReadOnlySpan<char> text) => Scan(text, null);

    /// <summary>
    /// Adds every whole-word match in <paramref name="text"/> to <paramref name="matches"/>, as
    /// (start, length) in no particular order; matches of different words or phrases may overlap.
    /// A possessive 's is not part of the match.
    /// </summary>
    public void FindAll(ReadOnlySpan<char> text, List<(int Start, int Length)> matches) => Scan(text, matches);

    // With no list, stops at the first match and returns whether there was one; with a list, returns false
    private bool Scan(ReadOnlySpan<char> text, List<(int Start, int Length)>? matches)
    {
        // Chat text may use the typographic apostrophe where the name has a straight one, or the
        // reverse; normalising both sides keeps every index the same, so the word checks still hold
        CountSteps(text.Length);
        // Stryker disable once Block : skips the copy when there is nothing to straighten; the copy finds the same
        if (!text.Contains(CurlyApostrophe))
        {
            return Find(text, matches);
        }

        // Stryker disable once Conditional,Equality : the stack and the heap hold the same characters
        Span<char> straight = text.Length <= 512 ? stackalloc char[text.Length] : new char[text.Length];
        text.Replace(straight, CurlyApostrophe, '\'');
        CountSteps(text.Length);
        return Find(straight, matches);
    }

    private bool Find(ReadOnlySpan<char> text, List<(int Start, int Length)>? matches)
    {
        for (var p = 0; p < parts.Length; p++)
        {
            var part = parts[p];
            // A phrase is found by its first word, since the spaces after it may be longer in the text
            var space = part.IndexOf(' ');
            // Stryker disable once Equality : no part starts with a space
            var firstWord = part.AsSpan(0, space < 0 ? part.Length : space);
            var offset = 0;
            while (
                // Stryker disable once Equality : at the end of the text, IndexOf finds nothing
                offset < text.Length)
            {
                // A stretched or spelled-out word is found by its first letter, in any case for spelled-out words
                // Stryker disable once Conditional : a phrase found by its first letter alone is still checked whole
                var found = runs == null
                    ? text[offset..].IndexOf(firstWord, comparison)
                    : text[offset..].IndexOf(part.AsSpan(0, 1), StringComparison.OrdinalIgnoreCase);
                CountSteps(found < 0 ? text.Length - offset : found + 1);
                if (found < 0)
                {
                    break;
                }

                var start = offset + found;
                // Only a word start is tried: inside a word, a run of the first letter (aaaa) would be read again
                // from each of its letters
                if (!StartsWord(text, start))
                {
                    offset = start + 1;
                    continue;
                }

                var end = runs == null ? MatchWritten(text, start, part) : MatchElongated(text, start, part, runs[p]);
                if (
                    // Stryker disable once Equality : a match is never empty, so end is -1 or past start
                    end > start
                    && EndsWord(text, end))
                {
                    if (matches == null)
                    {
                        return true;
                    }
                    matches.Add((start, end - start));
                    offset = end;
                }
                else
                {
                    offset = start + 1;
                }
            }
        }
        return false;
    }

    // The end of the part at start as written, each space matching a run of whitespace; -1 if it isn't there
    private int MatchWritten(ReadOnlySpan<char> text, int i, string part)
    {
        for (var k = 0; ;)
        {
            var space = part.IndexOf(' ', k);
            // Stryker disable once Equality : words are never empty, so space is never 0
            var word = part.AsSpan(k, (space < 0 ? part.Length : space) - k);
            CountSteps(word.Length);
            if (i + word.Length > text.Length || !text.Slice(i, word.Length).Equals(word, comparison))
            {
                return -1;
            }

            i += word.Length;
            // Stryker disable once Equality : words are never empty, so space is never 0
            if (space < 0)
            {
                return i;
            }

            i = SkipWhitespace(text, i);
            // Stryker disable once Equality : after a word, i is never 0
            if (i < 0)
            {
                return -1;
            }
            k = space + 1;
        }
    }

    // The end of the whitespace run at i; -1 if there is none
    private int SkipWhitespace(ReadOnlySpan<char> text, int i)
    {
        var end = i;
        while (end < text.Length && char.IsWhiteSpace(text[end]))
        {
            end++;
        }
        CountSteps(end - i + 1);
        return end > i ? end : -1;
    }

    // The end of the part at start, as written, stretched, spelled out or stuttered; -1 if it isn't there
    private int MatchElongated(ReadOnlySpan<char> text, int start, string part, (int Start, int Length)[] partRuns)
    {
        var end = MatchStretched(text, start, part, partRuns);
        // Stryker disable once Equality : end is -1 or past start, never 0
        if (end >= 0)
        {
            return end;
        }

        end = MatchSpelled(text, start, part, partRuns);
        // Stryker disable once Equality : end is -1 or past start, never 0
        return end >= 0 ? end : MatchStuttered(text, start, part, partRuns);
    }

    // Each letter may repeat: a run of the same letter in the part matches as written, longer to 3 or more
    // copies, or any longer at the end (Aliiice, Alicee), so Pol misses "pool" and Bob misses "boob"
    private int MatchStretched(ReadOnlySpan<char> text, int i, string part, (int Start, int Length)[] partRuns)
    {
        for (var r = 0; r < partRuns.Length; r++)
        {
            var (runStart, runLength) = partRuns[r];
            if (part[runStart] == ' ')
            {
                i = SkipWhitespace(text, i);
                // Stryker disable once Equality : after a word, i is never 0
                if (i < 0)
                {
                    return -1;
                }
                continue;
            }

            CountSteps(runLength);
            if (i + runLength > text.Length || !text.Slice(i, runLength).Equals(part.AsSpan(runStart, runLength), comparison))
            {
                return -1;
            }

            // Extra copies may be in any case, as in "Aaalice"
            var end = i + runLength;
            var letter = part[runStart];
            if (char.IsLetter(letter))
            {
                while (end < text.Length && SameLetter(text[end], letter))
                {
                    end++;
                }
                CountSteps(end - (i + runLength) + 1);
            }

            var copies = end - i;
            if (copies != runLength && copies < 3 && r < partRuns.Length - 1)
            {
                return -1;
            }
            i = end;
        }
        return i;
    }

    // Single letters split by single hyphens or spaces, all the same, in any case: A-L-I-C-E, y o u. The first
    // letter may repeat any number of times (A-A-L-I-C-E), the others as when stretched (A-L-I-I-I-C-E, A-L-I-C-E-E)
    private int MatchSpelled(ReadOnlySpan<char> text, int start, string part, (int Start, int Length)[] partRuns)
    {
        // A single letter right next to the letters, whatever is between them, isn't part of the name: "h a l o"
        // doesn't spell "al", and neither do "I A-L", "I,A-L" or "A A-L". Checked before the letters are read, so
        // in "a a a a" each letter after the first is turned down at once instead of reading on to the end.
        // Before the letters, StartsWord already handles an apostrophe
        if (part.Length < 2 || start + 1 >= text.Length || text[start + 1] is not (' ' or '-')
            || (start >= 2 && IsLoneLetter(text, start - 2)))
        {
            return -1;
        }

        var separator = text[start + 1];
        // The index of the next letter
        var i = start;
        for (var r = 0; r < partRuns.Length; r++)
        {
            var (runStart, runLength) = partRuns[r];
            var letter = part[runStart];
            if (!char.IsLetter(letter))
            {
                return -1;
            }

            var copies = 0;
            while (i < text.Length && (i == start || text[i - 1] == separator) && IsLoneLetter(text, i) && SameLetter(text[i], letter))
            {
                copies++;
                i += 2;
            }
            CountSteps(copies + 1);
            if (copies < runLength || (copies != runLength && copies < 3 && r > 0 && r < partRuns.Length - 1))
            {
                return -1;
            }
        }
        var end = i - 1;

        // Likewise a single letter just after them. There an apostrophe joins rather than separates, so the word
        // checks handle it ("A-L's")
        var after = end + 1 < text.Length && text[end] != '\'' && IsLoneLetter(text, end + 1);
        return after ? -1 : end;
    }

    // The first letter stuttered with hyphens before the name as written or stretched: R-Rose, r-r-Roooose
    private int MatchStuttered(ReadOnlySpan<char> text, int start, string part, (int Start, int Length)[] partRuns)
    {
        var i = start;
        while (i + 1 < text.Length && text[i + 1] == '-' && IsLoneLetter(text, i) && SameLetter(text[i], part[0]))
        {
            i += 2;
        }
        CountSteps((i - start) / 2 + 1);
        // Stryker disable once Conditional,Equality : with no stutter, i is start, where MatchStretched already failed
        return i > start ? MatchStretched(text, i, part, partRuns) : -1;
    }

    // Every loop over the text counts what it reads here, or MatchScalingTests can't see its work grow. Always on:
    // it adds about 20 ns to a chat line's ~420 ns of matching (5%), measured on Release builds in December 2026.
    // Stryker skips calls to it (ignore-methods in stryker-config.json), as the count is a measuring aid, not behaviour
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void CountSteps(long n) => steps += n;

    private static bool IsLoneLetter(ReadOnlySpan<char> text, int i) =>
        IsWordChar(text[i]) && (i == 0 || !IsWordChar(text[i - 1])) && (i + 1 == text.Length || !IsWordChar(text[i + 1]));

    private static bool SameLetter(char a, char b) => char.ToUpperInvariant(a) == char.ToUpperInvariant(b);

    // Runs of the same letter, in any case; every other character is a run of its own
    private static (int Start, int Length)[] Runs(string part)
    {
        var result = new List<(int Start, int Length)>();
        for (var i = 0; i < part.Length;)
        {
            var end = i + 1;
            if (char.IsLetter(part[i]))
            {
                while (end < part.Length && SameLetter(part[end], part[i]))
                {
                    end++;
                }
            }
            result.Add((i, end - i));
            i = end;
        }
        return [.. result];
    }

    private static bool StartsWord(ReadOnlySpan<char> text, int i) =>
        i == 0 || !(IsWordChar(text[i - 1]) || (IsJoiner(text[i - 1]) && i >= 2 && IsWordChar(text[i - 2])));

    private static bool EndsWord(ReadOnlySpan<char> text, int i)
    {
        if (i == text.Length || (!IsWordChar(text[i]) && !IsJoinedOn(text, i)))
        {
            return true;
        }

        // Possessive: Alice's, ALICE'S. An apostrophe only gets here joined on, so a letter follows it
        return text[i] == '\''
            && (text[i + 1] is 's' or 'S')
            && (i + 2 == text.Length || !IsWordChar(text[i + 2]));
    }

    private static bool IsJoinedOn(ReadOnlySpan<char> text, int i) =>
        IsJoiner(text[i]) && i + 1 < text.Length && IsWordChar(text[i + 1]);

    // Japanese writes no spaces between words, so a name runs straight into an honorific or particle (Aliceさん,
    // Aliceが). Its characters never join a word, so a word may start or end next to any of them
    private static bool IsWordChar(char c) => char.IsLetterOrDigit(c) && !IsJapanese(c);

    private static bool IsJapanese(char c) => c is
        (>= '\u3005' and <= '\u3006') // 々 〆
        or (>= '\u3041' and <= '\u30FF') // hiragana, katakana, ー
        or (>= '\u31F0' and <= '\u31FF') // small katakana for Ainu
        or (>= '\u3400' and <= '\u4DBF') // kanji, extension A
        or (>= '\u4E00' and <= '\u9FFF') // kanji
        or (>= '\uF900' and <= '\uFAD9') // compatibility kanji
        or (>= '\uFF66' and <= '\uFF9F'); // halfwidth katakana

    // Curly apostrophes are already straightened by IsMatch
    private static bool IsJoiner(char c) => c is '\'' or '-';
}
