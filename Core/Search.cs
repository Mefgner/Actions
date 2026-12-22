using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Actions;

internal sealed record SearchHit(Suggestion Item, double Score);
internal sealed record ModelPrediction(string Command, int? Percent, double Confidence);

/// <summary>Turns typed text into at most three ranked commands and apps, plus matching files, and merges model predictions into them.</summary>
/// <remarks>
/// Order: web prefix, URL, path, inline tools, blocking words, commands and apps, files. The first four return at once.
/// Files follow in FindScored as extra rows, up to MaxFiles. Every word of the query must be in the file's name or extension.
/// A number is a level for a command, but part of the name for an app. Both readings are scored.
/// An empty result is a valid answer for negation, "close" and numbers out of range. Do not add a guess.
/// Words and grammar of other languages belong in the search section of locales/*.json. RebuildRules merges every pack.
/// </remarks>
internal static class Search
{
    const double LexicalCutoff = 0.58;
    const double StrongLexicalThreshold = 0.88;
    const double StandaloneModelThreshold = 0.80;
    const double HybridModelThreshold = 0.50;
    internal const int MaxFiles = 5;

    // English core grammar (always active, even with zero language overlays).
    static readonly string[] CoreLeadingVerbs = ["open", "launch", "show", "start", "set", "folder", "run"];
    static readonly string[] CoreFormulaPrefixes = ["calculate", "calculator", "calc", "compute", "evaluate", "solve", "convert",
        "what is", "what's", "what’s", "whats", "how much is"];
    static readonly string[] CoreBlockingWords = ["not", "never", "cancel", "don't", "don’t", "close", "quit", "exit", "delete", "minimize"];
    static readonly string[] CoreInvalidNumberWords = ["minus"];
    static readonly string[] CoreTrailingPrepositions = ["to", "at", "by"];
    const string BaseKeyboardLayout = "qwertyuiop[]asdfghjkl;'zxcvbnm,.";

    static readonly Regex NumberToken = new(
        @"(?:(?<=^|\s)|(?<=[^\d\s]))(\d{1,4})\s*%?(?=$|\s)",
        RegexOptions.Compiled);

    static readonly Regex NameToken = new(@"\p{L}+|\d+", RegexOptions.Compiled);
    static readonly Regex FormulaEnd = new(@"\s*=?\s*\??$", RegexOptions.Compiled);

    // Reduces Latin spelling to its sound, so a transliterated name meets the original ("kod" and "code").
    static readonly (Regex Spelling, string Sound)[] SoundRules = new (string, string)[]
    {
        ("ck", "k"), ("ph", "f"), ("th", "t"), ("dj", "j"), ("c(?=[eiy])", "s"), ("c(?!h)", "k"), ("w", "v"), ("x", "ks"),
        ("q", "k"), ("y", "i"), ("ee|ea", "i"), ("oo", "u"), (@"(?<=\p{L}{2}[^\Waeiou\d])e(?!\p{L})", ""), (@"(\p{L})\1+", "$1")
    }.Select(rule => (new Regex(rule.Item1, RegexOptions.Compiled), rule.Item2)).ToArray();

    static Regex leadingVerbs = null!;
    static Regex formulaPrefix = null!;
    static Dictionary<char, string> transliteration = [];
    static string[] appVerbPrefixes = [];
    static Dictionary<string, string[]> appAliases = [];
    static Regex blockingIntent = null!;
    static Regex invalidNumber = null!;
    static Regex trailingPreposition = null!;
    static Dictionary<char, char> charFold = [];
    static string[] overlayLayouts = [];
    static Dictionary<Command, string[]> allAliases = [];
    static Dictionary<Command, string[]> aliasVocab = [];
    static Dictionary<Command, string[]> increaseAliases = [];
    static Dictionary<Command, string[]> increaseVocab = [];
    static Dictionary<Command, string[]> decreaseAliases = [];
    static Dictionary<Command, string[]> decreaseVocab = [];

    static Search()
    {
        Localization.OverlaysChanged += RebuildRules;
        RebuildRules();
    }

    /// <summary>
    /// Rebuilds search rules from the English core plus every loaded language overlay in locales/*.json.
    /// </summary>
    static void RebuildRules()
    {
        var verbs = new List<string>(CoreLeadingVerbs);
        var formulas = new List<string>(CoreFormulaPrefixes);
        var letters = new Dictionary<char, string>();
        var blocking = new List<string>(CoreBlockingWords);
        var invalidWords = new List<string>(CoreInvalidNumberWords);
        var prepositions = new List<string>(CoreTrailingPrepositions);
        var folds = new Dictionary<char, char>();
        var layouts = new List<string>();

        foreach (var pack in Localization.Overlays)
        {
            var s = pack.Search;
            if (s == null) continue;
            if (s.LeadingVerbs != null) verbs.AddRange(s.LeadingVerbs);
            if (s.FormulaPrefixes != null) formulas.AddRange(s.FormulaPrefixes);
            foreach (var (from, to) in s.Transliteration ?? [])
                if (from.Length == 1 && to != null) letters[char.ToLowerInvariant(from[0])] = to.ToLowerInvariant();
            if (s.BlockingWords != null) blocking.AddRange(s.BlockingWords);
            if (s.InvalidNumberWords != null) invalidWords.AddRange(s.InvalidNumberWords);
            if (s.TrailingPrepositions != null) prepositions.AddRange(s.TrailingPrepositions);
            if (s.CharFold != null)
            {
                foreach (var (from, to) in s.CharFold)
                {
                    if (from.Length == 1 && to.Length == 1)
                        folds[char.ToLowerInvariant(from[0])] = char.ToLowerInvariant(to[0]);
                }
            }
            if (!string.IsNullOrEmpty(s.KeyboardLayout) && s.KeyboardLayout.Length == BaseKeyboardLayout.Length)
                layouts.Add(s.KeyboardLayout.ToLowerInvariant());
        }

        charFold = folds;
        transliteration = letters;
        overlayLayouts = layouts.ToArray();
        appVerbPrefixes = verbs.Select(Normalize).Where(v => v.Length >= 4).Distinct().ToArray();
        appAliases = Localization.Overlays
            .SelectMany(pack => pack.Search?.AppAliases ?? [])
            .GroupBy(pair => Normalize(pair.Key))
            .ToDictionary(g => g.Key, g => g.SelectMany(pair => pair.Value)
                .Where(a => !string.IsNullOrWhiteSpace(a)).Select(Normalize).Distinct().ToArray());

        static string JoinEscaped(IEnumerable<string> words) =>
            string.Join("|", words
                .Where(w => !string.IsNullOrWhiteSpace(w))
                .Select(w => w.Trim().ToLowerInvariant())
                .Distinct(StringComparer.Ordinal)
                .OrderByDescending(w => w.Length)
                .Select(Regex.Escape));

        leadingVerbs = new Regex($@"^(?:(?:{JoinEscaped(verbs)}) )+", RegexOptions.Compiled);
        formulaPrefix = new Regex($@"^(?:(?:{JoinEscaped(formulas)})\s*:?\s+)+(?=.*\d)", RegexOptions.Compiled);
        blockingIntent = new Regex($@"(?:^|\s)(?:{JoinEscaped(blocking)})(?:\s|$)", RegexOptions.Compiled);
        invalidNumber = new Regex($@"(?:[-−]\s*\d|(?:{JoinEscaped(invalidWords)})\s+\d)", RegexOptions.Compiled);
        trailingPreposition = new Regex($@"(?:\s+(?:{JoinEscaped(prepositions)}))+$", RegexOptions.Compiled);

        static string[] BuildVocab(string[] aliases) =>
            aliases.SelectMany(a => a.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                .Distinct(StringComparer.Ordinal).ToArray();

        allAliases = ActionCatalog.All.ToDictionary(
            spec => spec.Id,
            spec => spec.AllAliases().Select(Normalize).Distinct(StringComparer.Ordinal).ToArray());
        aliasVocab = allAliases.ToDictionary(kv => kv.Key, kv => BuildVocab(kv.Value));

        increaseAliases = ActionCatalog.All.ToDictionary(
            spec => spec.Id,
            spec => spec.AllIncreaseAliases().Select(Normalize).Distinct(StringComparer.Ordinal).ToArray());
        increaseVocab = increaseAliases.ToDictionary(kv => kv.Key, kv => BuildVocab(kv.Value));

        decreaseAliases = ActionCatalog.All.ToDictionary(
            spec => spec.Id,
            spec => spec.AllDecreaseAliases().Select(Normalize).Distinct(StringComparer.Ordinal).ToArray());
        decreaseVocab = decreaseAliases.ToDictionary(kv => kv.Key, kv => BuildVocab(kv.Value));
    }

    public static Suggestion? FromModel(string name, int? percent)
    {
        var found = ActionCatalog.FindByModelCommand(name);
        if (found == null) return null;
        var (spec, sign) = found.Value;
        if (sign != 0)
        {
            if (percent != null && percent is not (>= 1 and <= 100)) return null;
            return spec.ToSuggestion(delta: sign * (percent ?? spec.DefaultStep));
        }
        if (spec.SupportsPercent)
        {
            if (percent is not (>= 0 and <= 100)) return null;
        }
        else if (percent != null)
        {
            return null;
        }
        return spec.ToSuggestion(percent);
    }

    public static Suggestion[] Find(string input) =>
        FindScored(input).Select(x => x.Item).ToArray();

    public static SearchHit[] FindScored(string input)
    {
        var trimmed = input.Trim();
        var raw = Normalize(input);
        if (raw == "")
            return UsageHistory.Frequent().Select(x => new SearchHit(x, 1.0)).ToArray();

        // 1. Explicit web search prefix ("? query", "g query", "yt query", "wiki query").
        var explicitSearch = WebTools.TryParseExplicitSearch(trimmed);
        if (explicitSearch is var (engine, searchQuery))
        {
            var title = Localization.FormatTemplate(Localization.Ui.SearchWithFormat, engine.Name);
            var item = ActionCatalog.WebSearchSpec.ToSuggestion(
                titleOverride: title,
                subtitle: searchQuery,
                payload: engine.BuildUrl(searchQuery),
                kindOverride: engine.Name);
            return [new SearchHit(item, 1.0)];
        }

        // 2. Direct URL ("https://...", "localhost:3000", "github.com").
        var url = WebTools.TryParseUrl(trimmed);
        if (url != null)
        {
            var item = ActionCatalog.OpenUrlSpec.ToSuggestion(
                titleOverride: Localization.Ui.OpenLinkTitle,
                subtitle: url,
                payload: url);
            return [new SearchHit(item, 1.0)];
        }

        // 3. Existing local path ("C:\Users\...", "%AppData%", "~\Desktop").
        var localPath = WebTools.TryParseExistingPath(trimmed);
        if (localPath != null)
        {
            var item = ActionCatalog.OpenPathSpec.ToSuggestion(
                titleOverride: Localization.Ui.OpenPathTitle,
                subtitle: localPath,
                payload: localPath);
            return [new SearchHit(item, 1.0)];
        }

        // 4. Inline formula / unit / dev converter ("2+2*5", "15% of 200", "120 km to mi", "0xff", "uuid"), also after "calculate" or "what is".
        var inline = InlineTools.TryEvaluate(trimmed) ?? EvaluateRequest(raw, raw);
        foreach (var layout in overlayLayouts)
            inline ??= EvaluateRequest(SwapLayout(raw, layout), raw);
        if (inline != null)
        {
            var item = ActionCatalog.InlineResultSpec.ToSuggestion(
                titleOverride: inline.DisplayValue,
                subtitle: inline.Label,
                payload: inline.CopyValue);
            return [new SearchHit(item, 1.0)];
        }

        // A blocking word may still be a part of a file name.
        if (blockingIntent.IsMatch(raw))
            return ScoreFiles(raw, 1.0);

        var hits = ScoreQuery(raw, 1.0);
        if (hits.Length > 0) return hits;

        // Retry with swapped keyboard layouts from installed overlays (e.g. QWERTY <-> ЙЦУКЕН).
        foreach (var layout in overlayLayouts)
        {
            var swapped = SwapLayout(raw, layout);
            if (swapped == raw || blockingIntent.IsMatch(swapped)) continue;
            var recovered = ScoreQuery(swapped, 0.96);
            if (recovered.Length > 0) return recovered;
        }

        return [];
    }

    // Drops the words around a formula. Pass text in another layout to recognize them there. The formula comes from raw.
    static InlineResult? EvaluateRequest(string text, string raw)
    {
        var formula = FormulaEnd.Replace(raw[formulaPrefix.Match(text).Length..], "");
        return formula == raw ? null : InlineTools.TryEvaluate(formula);
    }

    public static Suggestion? BuildWebFallback(string input)
    {
        var trimmed = input.Trim();
        var raw = Normalize(trimmed);
        if (raw.Length < 2 || blockingIntent.IsMatch(raw) || invalidNumber.IsMatch(raw))
            return null;
        // Don't offer web search for out-of-range volume typos like "volume 101" or "громкость 101".
        var nums = NumberToken.Matches(raw);
        if (nums.Count == 1 && int.TryParse(nums[0].Groups[1].Value, out int n) && n > 100)
        {
            var withoutNum = Regex.Replace(NumberToken.Replace(raw, " "), @"\s+", " ").Trim();
            if (allAliases[Command.Volume].Any(a => a == withoutNum))
                return null;
        }
        var engine = WebTools.ActiveEngine;
        return ActionCatalog.WebSearchSpec.ToSuggestion(
            titleOverride: Localization.FormatTemplate(Localization.Ui.SearchWithFormat, engine.Name),
            subtitle: trimmed,
            payload: engine.BuildUrl(trimmed),
            kindOverride: engine.Name);
    }

    public static bool NeedsModel(string input, SearchHit[] lexical)
    {
        var raw = Normalize(input);
        if (raw.Length < 4 || blockingIntent.IsMatch(raw))
            return false;
        // A file with a matching name does not answer a request for an action.
        return !lexical.Any(hit => hit.Item.Id != Command.File && hit.Score >= StrongLexicalThreshold);
    }

    /// <summary>
    /// Fuses instant fuzzy/lexical hits with semantic ML predictions.
    /// Standalone ML suggestions keep a strict 0.80 floor; hybrid agreement boosts shared candidates.
    /// </summary>
    public static SearchHit[] Merge(SearchHit[] lexical, ModelPrediction[] ml)
    {
        if (ml.Length == 0) return lexical;

        // Several app shortcuts can share LaunchApp. Only merge built-in commands by ID.
        var combined = lexical.ToList();

        foreach (var pred in ml)
        {
            var suggestion = FromModel(pred.Command, pred.Percent);
            if (suggestion == null) continue;

            int index = combined.FindIndex(h => h.Item.Id == suggestion.Id);
            if (index >= 0)
            {
                var existing = combined[index];
                if (pred.Confidence < HybridModelThreshold) continue;
                var mergedItem = (existing.Item.Percent == null && suggestion.Percent != null)
                    || (existing.Item.Delta == null && suggestion.Delta != null)
                    ? suggestion
                    : existing.Item;
                double boosted = Math.Min(1.05, Math.Max(existing.Score, pred.Confidence) + 0.12);
                combined[index] = new SearchHit(mergedItem, boosted);
            }
            else if (pred.Confidence >= StandaloneModelThreshold)
            {
                combined.Add(new SearchHit(suggestion, pred.Confidence * 0.90));
            }
        }

        var ranked = combined
            .OrderByDescending(x => x.Score)
            .ThenBy(x => Array.FindIndex(ActionCatalog.All, a => a.Id == x.Item.Id))
            .ToArray();
        var kept = ranked.Where(hit => hit.Item.Id != Command.File).Take(3).ToHashSet();
        return ranked.Where(hit => hit.Item.Id == Command.File || kept.Contains(hit)).ToArray();
    }

    static SearchHit[] ScoreQuery(string raw, double multiplier)
    {
        var query = leadingVerbs.Replace(raw, "");
        if (query == "") return [];

        var scored = new List<SearchHit>();
        var numbers = NumberToken.Matches(query);
        if (numbers.Count == 0 && !invalidNumber.IsMatch(query))
            ScoreCommands(query, null, multiplier, scored);
        else if (numbers.Count == 1 && !invalidNumber.IsMatch(query)
            && int.TryParse(numbers[0].Groups[1].Value, out int level) && level <= 100)
        {
            string setting = Regex.Replace(NumberToken.Replace(query, " "), @"\s+", " ").Trim();
            setting = trailingPreposition.Replace(setting, "").Trim();
            setting = leadingVerbs.Replace(setting, "").Trim();
            // One or two letters barely name a setting. Joined to the digits ("t3", "f1") they are a name.
            int start = numbers[0].Index;
            bool joined = start > 0 && query[start - 1] != ' ';
            if (setting.Length >= 3)
                ScoreCommands(setting, level, multiplier, scored);
            else if (setting != "" && !joined)
                ScoreCommands(setting, level, multiplier * 0.90, scored);
        }
        ScoreApps(query, multiplier, scored);

        return scored
            .OrderByDescending(x => x.Score)
            .ThenBy(x => x.Item.Id == Command.LaunchApp ? int.MaxValue : Array.FindIndex(ActionCatalog.All, a => a.Id == x.Item.Id))
            .Take(3)
            .Concat(ScoreFiles(query, multiplier))
            .OrderByDescending(x => x.Score) // Stable, so a command or app wins a tie with a file
            .ToArray();
    }

    // Splitting names takes most of the time, and they rarely change between keystrokes.
    static readonly ConcurrentDictionary<string, (string[] Words, string[] Sounds)> fileWords = [];

    /// <summary>Finds files whose name contains every word of the query, in any order. The newest wins a tie.</summary>
    static SearchHit[] ScoreFiles(string query, double multiplier)
    {
        var words = NameWords(query);
        if (words.Sum(word => word.Length) < 2) return [];
        if (fileWords.Count > 20_000) fileWords.Clear();
        // Skipped after a layout swap, as for apps.
        var spelled = multiplier == 1.0 ? Transliterate(query) : query;
        var sounds = spelled == query ? [] : SoundWords(spelled);

        return FileIndex.All
            .Select(file =>
            {
                var name = fileWords.GetOrAdd(file.NormalizedStem, stem => (NameWords(stem), SoundWords(stem)));
                double score = ScoreFileName(name.Words, file.Extension, words);
                if (score == 0 && sounds.Length > 0)
                    score = 0.95 * ScoreFileName(name.Sounds, file.Extension, sounds);
                return (file, score: score * multiplier);
            })
            .Where(hit => hit.score > 0)
            .OrderByDescending(hit => hit.score).ThenByDescending(hit => hit.file.Seconds)
            .Take(MaxFiles)
            .Select(hit => new SearchHit(ActionCatalog.FileSpec.ToSuggestion(
                titleOverride: hit.file.Name, subtitle: hit.file.Meta, payload: hit.file.FilePath), hit.score))
            .ToArray();
    }

    // The weakest word decides, because one guessed word makes the whole match a guess.
    static double ScoreFileName(string[] name, string extension, string[] query)
    {
        double worst = 1;
        foreach (var word in query)
        {
            double best = word == extension ? 0.90 : 0;
            foreach (var part in name) best = Math.Max(best, ScoreNameWord(part, word));
            if (best == 0) return 0;
            worst = Math.Min(worst, best);
        }
        // Below an exact command or app name (0.95 and up).
        return worst * (query.Length == name.Length ? 0.94 : 0.92);
    }

    static double ScoreNameWord(string part, string word)
    {
        if (part == word) return 1;
        if (part.StartsWith(word, StringComparison.Ordinal)) return 0.97;
        if (char.IsDigit(word[0])) return 0; // A typo never changes a number
        // The same word with another ending, common in inflected languages.
        if (part.Length >= 4 && word.Length - part.Length <= 2 && word.StartsWith(part, StringComparison.Ordinal)) return 0.93;
        if (word.Length >= 3 && part.Contains(word, StringComparison.Ordinal)) return 0.85;
        int limit = word.Length >= 8 ? 2 : 1;
        if (word.Length < 5 || part[0] != word[0]) return 0;
        // Compare with the start of a longer word too, because the query may be unfinished.
        if (DamerauLevenshtein(part, word, limit) <= limit) return 0.80;
        return part.Length > word.Length && DamerauLevenshtein(part[..word.Length], word, 1) <= 1 ? 0.75 : 0;
    }

    static void ScoreCommands(string textQuery, int? parsedPercent, double multiplier, List<SearchHit> scored)
    {
        static double ScoreGroup(string[] aliases, string[] vocab, string textQuery)
        {
            double best = 0;
            foreach (var alias in aliases)
            {
                double s = ScoreAlias(alias, textQuery);
                if (s > best) best = s;
            }
            if (best < 0.84)
            {
                double bag = ScoreAcrossAliasVocab(vocab, textQuery);
                if (bag > best) best = bag;
            }
            return best;
        }

        foreach (var spec in ActionCatalog.All)
        {
            if (parsedPercent != null && !spec.SupportsPercent)
                continue;
            if (spec.NeedsVerb && !HasVerb(allAliases[spec.Id], textQuery))
                continue;

            double directScore = ScoreGroup(allAliases[spec.Id], aliasVocab[spec.Id], textQuery);
            double incScore = parsedPercent == 0 ? 0 : ScoreGroup(increaseAliases[spec.Id], increaseVocab[spec.Id], textQuery);
            double decScore = parsedPercent == 0 ? 0 : ScoreGroup(decreaseAliases[spec.Id], decreaseVocab[spec.Id], textQuery);

            // Pick the single best interpretation for this action (absolute vs relative up/down).
            double best = directScore;
            Suggestion candidate = spec.ToSuggestion(parsedPercent);
            if (incScore > best)
            {
                best = incScore;
                candidate = spec.ToSuggestion(delta: +(parsedPercent ?? spec.DefaultStep));
            }
            if (decScore > best)
            {
                best = decScore;
                candidate = spec.ToSuggestion(delta: -(parsedPercent ?? spec.DefaultStep));
            }

            best *= multiplier;
            if (best >= LexicalCutoff)
                scored.Add(new SearchHit(candidate, best));
        }
    }

    static bool HasVerb(string[] aliases, string query)
    {
        var words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return aliases.Select(alias => alias.Split(' ')[0]).Distinct()
            .Any(verb => words.Any(word => word[0] == verb[0] && (verb.StartsWith(word, StringComparison.Ordinal)
                || word.StartsWith(verb, StringComparison.Ordinal) || ScoreToken(verb, word) >= 0.60)));
    }

    // Matches installed apps by the whole query, digits included.
    static void ScoreApps(string query, double multiplier, List<SearchHit> scored)
    {
        string appQuery = query;
        int space = query.IndexOf(' ');
        if (space >= 4 && IsAppQuery(query[(space + 1)..]))
        {
            string first = query[..space];
            if (appVerbPrefixes.Any(v => v[0] == first[0] && DamerauLevenshtein(v, first, 1) == 1))
                appQuery = query[(space + 1)..];
        }
        if (!IsAppQuery(appQuery)) return;

        var words = NameWords(appQuery);
        var numbers = words.Where(word => char.IsDigit(word[0])).ToArray();
        bool named = numbers.Length > 0 && IsAppQuery(string.Concat(words));
        // Skipped after a layout swap: two guesses in a row turn ordinary words into app names.
        var spelled = multiplier == 1.0 ? Transliterate(appQuery) : appQuery;
        var sounds = spelled == appQuery ? [] : SoundWords(spelled);
        bool pronounced = IsAppQuery(string.Concat(sounds));

        foreach (var app in AppIndex.All)
        {
            var nameWords = NameWords(app.NormalizedName);
            double nameScore = 0;
            // A typo never changes a version: "2019" is not a misspelled "2022".
            if (numbers.All(nameWords.Contains))
            {
                nameScore = ScoreAlias(app.NormalizedName, query);
                if (appQuery != query)
                    nameScore = Math.Max(nameScore, ScoreAlias(app.NormalizedName, appQuery));
            }
            if (named)
                nameScore = Math.Max(nameScore, ScoreWords(nameWords, words));
            if (pronounced)
                nameScore = Math.Max(nameScore, 0.97 * ScoreWords(SoundWords(app.NormalizedName), sounds, bySound: true));
            // Aliases resolve only to real shortcuts and never supply a launch path.
            if (appAliases.TryGetValue(app.NormalizedName, out var names))
                foreach (var name in names)
                    if (name.StartsWith(appQuery, StringComparison.Ordinal))
                        nameScore = Math.Max(nameScore, name == appQuery ? 1.0 : 0.92);
            double appScore = nameScore * multiplier * 0.95;
            if (appScore >= 0.72)
            {
                var item = ActionCatalog.LaunchAppSpec.ToSuggestion(
                    titleOverride: app.Name,
                    payload: app.ShortcutPath);
                scored.Add(new SearchHit(item, appScore));
            }
        }
    }

    // Two characters are enough only for a letter with a digit ("t3").
    static bool IsAppQuery(string text) =>
        text.Length >= 3 || (text.Length == 2 && text.Any(char.IsLetter) && text.Any(char.IsDigit));

    // Splits letters from digits and drops punctuation, so "7zip", "7 zip" and "7-Zip" are the same.
    static string[] NameWords(string text) => NameToken.Matches(text).Select(m => m.Value).ToArray();

    static string Transliterate(string text) =>
        string.Concat(text.Select(c => transliteration.TryGetValue(c, out var latin) ? latin : c.ToString()));

    static string[] SoundWords(string text)
    {
        foreach (var (spelling, sound) in SoundRules) text = spelling.Replace(text, sound);
        return NameWords(text);
    }

    // Finds the query words in the name, in order and next to each other. The last word may be unfinished.
    // A transliterated query may have a typo, because its spelling is a guess. A single word then needs more evidence.
    static double ScoreWords(string[] name, string[] query, bool bySound = false)
    {
        double best = 0;
        for (int start = 0; query.Length > 0 && start + query.Length <= name.Length; start++)
        {
            bool partial = false, typo = false, matched = true;
            for (int i = 0; i < query.Length && matched; i++)
            {
                string word = query[i], target = name[start + i];
                if (word == target) continue;
                if (i == query.Length - 1 && target.StartsWith(word, StringComparison.Ordinal)) partial = true;
                else if (bySound && word.Length >= 5 && word[0] == target[0] && DamerauLevenshtein(target, word, 1) == 1) typo = true;
                else matched = false;
            }
            if (!matched) continue;
            if (query.Length == 1 && ((start > 0 && (partial || char.IsDigit(query[0][0])))
                || (bySound && partial && query[0].Length < 4) || (typo && name.Length > 1))) continue;
            double score = start > 0 ? 0.82 : partial || query.Length < name.Length ? 0.92 : 1.0;
            best = Math.Max(best, typo ? score * 0.90 : score);
        }
        return best;
    }

    static double ScoreAlias(string alias, string query)
    {
        if (alias == query) return 1.00;
        if (alias.StartsWith(query, StringComparison.Ordinal)) return 0.92;
        if (query.Length >= 3 && alias.Contains(" " + query, StringComparison.Ordinal)) return 0.82;

        // Multi-token fuzzy/prefix/subsequence match.
        var qTokens = query.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var aTokens = alias.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (qTokens.Length >= 2 && aTokens.Length >= qTokens.Length)
        {
            double tokenSum = 0;
            var used = new bool[aTokens.Length];
            bool allMatched = true;
            foreach (var qt in qTokens)
            {
                double bestTok = 0;
                int bestIdx = -1;
                for (int i = 0; i < aTokens.Length; i++)
                {
                    if (used[i]) continue;
                    double ts = ScoreToken(aTokens[i], qt);
                    if (ts > bestTok) { bestTok = ts; bestIdx = i; }
                }
                if (bestIdx < 0 || bestTok < 0.60) { allMatched = false; break; }
                used[bestIdx] = true;
                tokenSum += bestTok;
            }
            if (allMatched)
                return Math.Min(0.86, (tokenSum / qTokens.Length) * 0.88);
        }

        // Single-phrase typo tolerance (Damerau-Levenshtein).
        if (query.Length >= 4)
        {
            int maxDist = query.Length >= 7 ? 2 : 1;
            int fullDist = DamerauLevenshtein(alias, query, maxDist);
            if (fullDist <= maxDist)
                return fullDist == 1 ? 0.76 : 0.64;

            if (query.Length >= 5 && alias.Length > query.Length)
            {
                int prefLen = Math.Min(alias.Length, query.Length + 1);
                int prefDist = DamerauLevenshtein(alias[..prefLen], query, 1);
                if (prefDist <= 1) return 0.68;
            }
        }

        return 0;
    }

    // Covers natural combinations across an action's aliases (e.g., "off audio" from "turn off sound" + "mute audio").
    static double ScoreAcrossAliasVocab(string[] vocab, string query)
    {
        var qTokens = query.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        if (qTokens.Length < 2 || vocab.Length < qTokens.Length) return 0;

        double sum = 0;
        var used = new bool[vocab.Length];
        foreach (var qt in qTokens)
        {
            double bestTok = 0;
            int bestIdx = -1;
            for (int i = 0; i < vocab.Length; i++)
            {
                if (used[i]) continue;
                double ts = ScoreToken(vocab[i], qt);
                if (ts > bestTok) { bestTok = ts; bestIdx = i; }
            }
            if (bestIdx < 0 || bestTok < 0.72) return 0;
            used[bestIdx] = true;
            sum += bestTok;
        }
        return Math.Min(0.83, (sum / qTokens.Length) * 0.84);
    }

    static double ScoreToken(string aliasToken, string queryToken)
    {
        if (aliasToken == queryToken) return 1.0;
        if (queryToken.Length >= 2 && aliasToken.StartsWith(queryToken, StringComparison.Ordinal)) return 0.90;
        if (queryToken.Length >= 3 && aliasToken[0] == queryToken[0] && IsSubsequence(queryToken, aliasToken)
            && queryToken.Length * 2 >= aliasToken.Length)
            return 0.72;
        if (queryToken.Length >= 4)
        {
            int maxDist = queryToken.Length >= 7 ? 2 : 1;
            int d = DamerauLevenshtein(aliasToken, queryToken, maxDist);
            if (d <= maxDist) return d == 1 ? 0.75 : 0.62;
        }
        return 0;
    }

    static bool IsSubsequence(string needle, string haystack)
    {
        int ni = 0;
        for (int hi = 0; hi < haystack.Length && ni < needle.Length; hi++)
            if (haystack[hi] == needle[ni]) ni++;
        return ni == needle.Length;
    }

    static int DamerauLevenshtein(string a, string b, int limit)
    {
        int n = a.Length, m = b.Length;
        if (Math.Abs(n - m) > limit) return limit + 1;
        if (n == 0) return m;
        if (m == 0) return n;

        var d = new int[n + 1, m + 1];
        for (int i = 0; i <= n; i++) d[i, 0] = i;
        for (int j = 0; j <= m; j++) d[0, j] = j;

        for (int i = 1; i <= n; i++)
        {
            int rowMin = limit + 1;
            for (int j = 1; j <= m; j++)
            {
                int cost = a[i - 1] == b[j - 1] ? 0 : 1;
                int v = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + cost);
                if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1])
                    v = Math.Min(v, d[i - 2, j - 2] + cost);
                d[i, j] = v;
                if (v < rowMin) rowMin = v;
            }
            if (rowMin > limit) return limit + 1;
        }
        return d[n, m];
    }

    static string Normalize(string input)
    {
        var lower = input.Trim().ToLowerInvariant();
        if (charFold.Count > 0)
        {
            var chars = lower.ToCharArray();
            bool changed = false;
            for (int i = 0; i < chars.Length; i++)
            {
                if (charFold.TryGetValue(chars[i], out var mapped))
                {
                    chars[i] = mapped;
                    changed = true;
                }
            }
            if (changed) lower = new string(chars);
        }
        return Regex.Replace(lower, @"\s+", " ");
    }

    static string SwapLayout(string text, string overlayLayout)
    {
        var chars = text.ToCharArray();
        bool changed = false;
        for (int i = 0; i < chars.Length; i++)
        {
            int en = BaseKeyboardLayout.IndexOf(chars[i]);
            if (en >= 0) { chars[i] = overlayLayout[en]; changed = true; continue; }
            int ov = overlayLayout.IndexOf(chars[i]);
            if (ov >= 0) { chars[i] = BaseKeyboardLayout[ov]; changed = true; }
        }
        return changed ? new string(chars) : text;
    }
}
