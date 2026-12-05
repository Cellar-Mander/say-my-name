using SayMyName.Core;

namespace SayMyName.Core.Tests;

/// <summary>
/// Matching runs on the game thread for every chat line, once per trigger word, so its work must grow no faster
/// than the line's length and the number of names, nicknames and custom words. Each test counts the characters
/// the matchers read (<see cref="NameMatcher.Steps"/>), not the time, at a size n and at 2n: linear work about
/// doubles, quadratic work about quadruples. Only loops that report through <c>NameMatcher.CountSteps</c> are
/// counted, so a new loop over the text must report there too (see "Per-frame code" in CONTRIBUTING.md).
/// </summary>
public class MatchScalingTests
{
    // Between linear (2) and quadratic (4), with room for fixed costs that don't double
    private const double MaxGrowth = 2.5;
    // Chat lines are capped near 500 characters; longer still shows the growth without fixed costs hiding it
    private const int LineLength = 2000;
    private const int TriggerCount = 200;

    // Each line repeats the piece to the length; the pieces are ordinary chat and the near misses each kind of
    // match tries hardest on: runs of the name's first letter, spelled-out and stuttered letters, long spaces
    // inside a phrase or nickname, curly apostrophes
    private static readonly string[] Pieces =
    [
        "hello there, how are you today? ",
        "Ali Alicia Smithy Smiths Al's ",
        "a",
        "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaa ",
        "a ",
        "a-",
        "A-L-I-C ",
        "good      ",
        "big      ",
        "Alice’s ",
    ];

    // Each piece with the lists matched in any case and as written, which compare differently
    public static TheoryData<string, bool> Cases
    {
        get
        {
            var cases = new TheoryData<string, bool>();
            foreach (var piece in Pieces)
            {
                cases.Add(piece, false);
                cases.Add(piece, true);
            }
            return cases;
        }
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void WorkGrowsLinearlyWithLineLength(string piece, bool caseSensitive)
    {
        AssertLinear(n => Steps(Repeat(piece, n), caseSensitive, names: "Alice Smith", nicknames: "Ally\nBig Al", customWords: "good morning\nalright"),
            LineLength);
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void WorkGrowsLinearlyWithTriggerCount(string piece, bool caseSensitive)
    {
        var line = Repeat(piece, 500);
        AssertLinear(n => Steps(line, caseSensitive, names: "Alice Smith", nicknames: Words(n, "a"), customWords: Words(n, "good ")), TriggerCount);
    }

    // The steps both matchers take on the line, as TextRules runs them, and as the highlighter does
    private static long Steps(string line, bool caseSensitive, string names, string nicknames, string customWords)
    {
        var name = new NameMatcher(names, caseSensitive, nicknames);
        var custom = NameMatcher.ForPhrases(customWords, caseSensitive);
        var matches = new List<(int Start, int Length)>();
        name.IsMatch(line);
        custom.IsMatch(line);
        name.FindAll(line, matches);
        custom.FindAll(line, matches);
        return name.Steps + custom.Steps;
    }

    private static void AssertLinear(Func<int, long> steps, int n)
    {
        var atN = steps(n);
        var at2N = steps(2 * n);
        Assert.True(atN > 0, "matching should read the line");
        var growth = (double)at2N / atN;
        Assert.True(growth <= MaxGrowth, $"doubling the size took {growth:F2} times the steps ({atN} to {at2N}); linear is about 2");
    }

    private static string Repeat(string piece, int length) =>
        string.Concat(Enumerable.Repeat(piece, length / piece.Length + 1))[..length];

    // n different words, one per line, each the prefix followed by letters spelling its index: aab, aac, ...
    private static string Words(int n, string prefix) =>
        string.Join('\n', Enumerable.Range(0, n).Select(i => prefix + Letters(i)));

    private static string Letters(int i) => i < 26 ? ((char)('a' + i)).ToString() : Letters(i / 26 - 1) + (char)('a' + i % 26);
}
