namespace Latchkey;

/// <summary>Random pronounceable names: letters only, 2 to 12 of them, first letter capital.</summary>
public static class NameGenerator
{
    public const int MinLength = 2, MaxLength = 12;

    // Letter classes. A letter written more than once is picked more often.
    private const string Vowels = "aaaeeeiioou";
    private const string Openers = "bdfghjklmnprstvwz" + "lmnrst" + "dk";   // consonants that may start a name or a syllable
    private const string Stops = "bdgkpt";                                  // may be followed by r at the start of a syllable
    private const string BeforeL = "bfgkps";                                // may be followed by l at the start of a syllable
    private const string Closers = "lmnrs";                                 // may close a syllable inside a name
    private const string Enders = "lmnrstdk" + "nrs";                       // consonants that may end a name
    private const string SecondVowelAfterOpen = "iu";                       // a, e, o may be followed by i or u (ai, ei, ou ...)

    // Fragments that must not appear anywhere in a result.
    private static readonly string[] Barred =
    {
        "fuck", "fuk", "fuc", "shit", "shyt", "cunt", "kunt", "cock", "kok", "dick", "dik", "piss", "tit", "ass", "arse", "anus", "anal",
        "cum", "kum", "jiz", "fag", "gay", "homo", "nig", "neg", "kike", "kik", "jew", "nazi", "naz", "hitl", "rape", "rapi", "slut",
        "whor", "hoe", "sex", "seks", "porn", "bitch", "bich", "twat", "wank", "damn", "hell", "satan", "kill", "die", "dead",
        "nud", "poo", "pee", "turd", "crap", "krap", "milf", "lesb", "tard", "spic", "spik", "chink", "gook", "wog", "paki", "coon",
        "kun", "dyke", "dike", "puss", "pus", "boob", "bub", "butt", "but", "bum", "suk", "suck", "lick", "lik", "isis", "kkk", "god",
        "jesu", "allah", "drug", "meth", "herp", "aids", "std", "vag", "peni", "pen", "blo", "orgy", "org", "semen", "sem", "skank",
        "muff", "muf", "dong", "dung", "wang", "nob", "knob", "nut", "mong", "gimp", "prik", "shag", "bang", "thot", "hag", "hump",
    };

    /// <summary>True if the text is 2 to 12 letters and nothing else.</summary>
    public static bool IsValid(string name) =>
        name.Length >= MinLength && name.Length <= MaxLength && name.All(c => (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z'));

    /// <summary>True if the text contains none of the barred fragments.</summary>
    public static bool IsClean(string name)
    {
        string lower = name.ToLowerInvariant();
        foreach (string bad in Barred)
            if (lower.Contains(bad, StringComparison.Ordinal)) return false;
        return true;
    }

    /// <summary>A new character name.</summary>
    public static string Name(Random random) => Make(random, 4, 8);

    /// <summary>A new surname: another made-up name, a little longer on average.</summary>
    public static string Surname(Random random) => Make(random, 5, 10);

    private static string Make(Random random, int shortest, int longest)
    {
        while (true)
        {
            string name = Build(random, random.Next(100) < 60 ? 2 : 3);
            if (name.Length < shortest || name.Length > longest) continue;
            if (!Pleasant(name) || !IsClean(name)) continue;
            return char.ToUpperInvariant(name[0]) + name[1..];
        }
    }

    /// <summary>
    /// Letters by rule only: syllables of [consonant group] vowel group
    /// [closing consonant], where
    ///  - a name starts with a vowel now and then, otherwise with a consonant group;
    ///  - a consonant group is one opener, or a stop + r, or one of b f g k p s + l,
    ///    or s + one of k m n p t, or s/t + h;
    ///  - a vowel group is one vowel, or sometimes a, e or o followed by i or u;
    ///  - inside a name a syllable may close with l, m, n, r or s, provided the
    ///    next syllable then starts with a single different consonant;
    ///  - a name ends on a vowel or on one of l m n r s t d k.
    /// </summary>
    private static string Build(Random random, int syllables)
    {
        var text = new System.Text.StringBuilder();
        bool closed = false; // the previous syllable ended on a consonant
        for (int i = 0; i < syllables; i++)
        {
            bool last = i == syllables - 1;
            if (i == 0 && random.Next(100) < 14)
            {
                // starts with a vowel
            }
            else if (closed || random.Next(100) < 78)
            {
                char c;
                do c = Pick(random, Openers); while (closed && (c == text[^1] || c == 'h' || c == 'w' || c == 'j'));
                text.Append(c);
            }
            else
            {
                switch (random.Next(4))
                {
                    case 0: text.Append(Pick(random, Stops)).Append('r'); break;
                    case 1: text.Append(Pick(random, BeforeL)).Append('l'); break;
                    case 2: text.Append('s').Append(Pick(random, "kmnpt")); break;
                    default: text.Append(Pick(random, "st")).Append('h'); break;
                }
            }

            char vowel = Pick(random, Vowels);
            text.Append(vowel);
            if (vowel is 'a' or 'e' or 'o' && random.Next(100) < 12) text.Append(Pick(random, SecondVowelAfterOpen));

            closed = false;
            if (last)
            {
                if (random.Next(100) < 55) text.Append(Pick(random, Enders));
            }
            else if (random.Next(100) < 25)
            {
                text.Append(Pick(random, Closers));
                closed = true;
            }
        }
        return text.ToString();
    }

    private static char Pick(Random random, string from) => from[random.Next(from.Length)];

    // No letter three times running, no more than three consonants or two vowels in a row.
    private static bool Pleasant(string lower)
    {
        int consonants = 0, vowels = 0;
        for (int i = 0; i < lower.Length; i++)
        {
            char c = lower[i];
            if (i >= 2 && lower[i - 1] == c && lower[i - 2] == c) return false;
            if ("aeiou".Contains(c)) { vowels++; consonants = 0; }
            else { consonants++; vowels = 0; }
            if (consonants > 3 || vowels > 2) return false;
        }
        return true;
    }
}
