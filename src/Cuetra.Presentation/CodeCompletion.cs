using System.Text.RegularExpressions;

namespace Cuetra.Presentation;

/// <summary>One suggestion in the code editor's autocomplete list. Insert is what goes in; Text is what is shown and matched.</summary>
public sealed record CompletionItem(string Text, string Kind, string Detail, string? Insert = null)
{
    public string InsertText => Insert ?? Text;
}

/// <summary>Suggestions for the word that starts at Start and ends at the cursor.</summary>
public sealed record CompletionResult(int Start, IReadOnlyList<CompletionItem> Items);

/// <summary>
/// Autocomplete for code steps, by what is written before the cursor: cuetra. and args. members,
/// variable names inside args["...", members of common modules and types, then keywords,
/// built-ins and names already used in the code. No language server: fast and always there.
/// </summary>
public static class CodeCompletion
{
    const int MaxItems = 80;

    public static CompletionResult? Suggest(string kind, string text, int caret, IReadOnlyList<string> variables, bool asked)
    {
        caret = Math.Clamp(caret, 0, text.Length);
        var start = caret;
        while (start > 0 && IsWordChar(text[start - 1])) start--;
        var prefix = text[start..caret];
        var csharp = kind == "code.csharp";
        var lineStart = text.LastIndexOf('\n', Math.Max(0, start - 1)) + 1;
        var before = text[lineStart..start];

        // Inside args["  or  args['  : the recipe's variables.
        var inArgs = Regex.Match(before, @"(?:args(?:\.(?:get|Get(?:<[^>]*>)?|ContainsKey|Remove|TryGetValue|pop))?|cuetra\.(?:get|set|Get(?:<[^>]*>)?|Set))\s*[\[(]\s*[""']$");
        if (inArgs.Success)
            return Result(start, prefix, variables.Select(v => new CompletionItem(v, "variable", "%" + v + "%")), asked: true);

        if (InStringOrComment(before, csharp)) return null;

        // After a dot: members of what is in front of it.
        if (before.EndsWith('.'))
        {
            var owner = Regex.Match(before, @"([A-Za-z_][\w]*)\.$");
            if (!owner.Success) return null;
            var members = (csharp ? CSharpMembers : PythonMembers).GetValueOrDefault(owner.Groups[1].Value);
            return members is null ? null : Result(start, prefix, members, asked: true);
        }

        if (!asked && prefix.Length < 2) return null;
        var words = new List<CompletionItem>();
        words.AddRange(csharp ? CSharpTop : PythonTop);
        var known = new HashSet<string>(words.Select(w => w.Text), StringComparer.Ordinal);
        foreach (Match m in Regex.Matches(text, @"\b[A-Za-z_][A-Za-z0-9_]{2,}\b"))
        {
            var w = m.Value;
            if (m.Index == start || !known.Add(w)) continue;
            words.Add(new CompletionItem(w, "name", "used in this code"));
        }
        return Result(start, prefix, words, asked);
    }

    static CompletionResult? Result(int start, string prefix, IEnumerable<CompletionItem> all, bool asked)
    {
        var list = all.ToList();
        var items = list.Where(i => i.Text.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            .Concat(prefix.Length > 0 ? list.Where(i => !i.Text.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && i.Text.Contains(prefix, StringComparison.OrdinalIgnoreCase)) : Enumerable.Empty<CompletionItem>())
            .Take(MaxItems).ToList();
        if (items.Count == 0) return null;
        // Nothing to add when the only suggestion is exactly what is typed.
        if (!asked && items.Count == 1 && items[0].Text == prefix) return null;
        return new CompletionResult(start, items);
    }

    static bool IsWordChar(char c) => char.IsLetterOrDigit(c) || c == '_';

    /// <summary>A rough look at the line so far: an odd number of quotes, or a comment marker outside quotes.</summary>
    static bool InStringOrComment(string line, bool csharp)
    {
        char? quote = null;
        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (quote is { } q)
            {
                if (c == '\\') i++;
                else if (c == q) quote = null;
                continue;
            }
            if (c is '"' or '\'') quote = c;
            else if (!csharp && c == '#') return true;
            else if (csharp && c == '/' && i + 1 < line.Length && line[i + 1] == '/') return true;
        }
        return quote is not null;
    }

    static CompletionItem K(string word) => new(word, "keyword", "keyword");
    static CompletionItem F(string name, string detail, string? insert = null) => new(name, "function", detail, insert ?? name + "(");
    static CompletionItem P(string name, string detail) => new(name, "value", detail);
    static CompletionItem M(string name, string detail) => new(name, "module", detail);

    static readonly CompletionItem[] PythonTop =
    [
        P("args", "the recipe's variables: args[\"user\"]"), P("cuetra", "say, step, log, stop, simulated"),
        P("StepFailed", "raised when a step called with cuetra.step fails"), P("StopRecipe", "raised by cuetra.stop()"),
        .. "False None True and as assert async await break class continue def del elif else except finally for from global if import in is lambda nonlocal not or pass raise return try while with yield".Split(' ').Select(K),
        F("print", "writes a line to Activity"), F("len", "how many items"), F("str", "turn into text"), F("int", "turn into a whole number"),
        F("float", "turn into a decimal number"), F("bool", "turn into True or False"), F("list", "a new list"), F("dict", "a new dictionary"),
        F("set", "a new set"), F("tuple", "a new tuple"), F("range", "numbers from start to stop"), F("enumerate", "items with their position"),
        F("zip", "pair up lists"), F("sorted", "a sorted copy"), F("reversed", "backwards"), F("min", "the smallest"), F("max", "the largest"),
        F("sum", "add them up"), F("abs", "without the minus sign"), F("round", "round a number"), F("any", "True if any is true"),
        F("all", "True if all are true"), F("isinstance", "is it of this type"), F("map", "apply to each item"), F("filter", "keep matching items"),
        F("open", "open a file"), F("repr", "text that shows the value"),
        M("random", "import random: random numbers and choices"), M("math", "import math"), M("time", "import time"), M("json", "import json"),
        M("datetime", "import datetime"), M("re", "import re: patterns in text"),
        P("Exception", "the base of most errors"), P("ValueError", "a value that does not fit"), P("KeyError", "a missing dictionary key"),
    ];

    static readonly Dictionary<string, CompletionItem[]> PythonMembers = new(StringComparer.Ordinal)
    {
        ["cuetra"] = new[]
        {
            F("say", "say(text): sends a chat message"), F("step", "step(kind, **settings): runs any Cuetra step"),
            F("log", "log(text): writes a line to Activity"), F("stop", "stop(): ends the recipe here", "stop()"),
            F("get", "get(name, default): a variable"), F("set", "set(name, value): sets a variable"),
            P("simulated", "True in a test run"), P("recipe", "the recipe's name"), P("version", "the script contract version"),
        },
        ["args"] = new[] { F("get", "get(name, default)"), F("keys", "all variable names", "keys()"), F("items", "names and values", "items()"), F("pop", "pop(name): take one out") },
        ["random"] = new[] { F("randint", "randint(a, b): a whole number from a to b"), F("choice", "choice(list): one item at random"), F("shuffle", "shuffle(list): mix in place"), F("random", "a number from 0 to 1", "random()"), F("uniform", "uniform(a, b)"), F("sample", "sample(list, k)") },
        ["math"] = new[] { F("floor", "round down"), F("ceil", "round up"), F("sqrt", "square root"), F("pow", "power"), P("pi", "3.14159..."), F("isclose", "nearly equal") },
        ["time"] = new[] { F("time", "seconds since 1970", "time()"), F("sleep", "sleep(seconds): wait") },
        ["json"] = new[] { F("dumps", "dumps(value): to JSON text"), F("loads", "loads(text): from JSON text") },
        ["datetime"] = new[] { P("datetime", "a date and time"), P("date", "a date"), P("timedelta", "a length of time") },
        ["re"] = new[] { F("search", "search(pattern, text)"), F("match", "match(pattern, text)"), F("sub", "sub(pattern, new, text)"), F("findall", "findall(pattern, text)") },
    };

    static readonly CompletionItem[] CSharpTop =
    [
        P("args", "the recipe's variables: args[\"user\"], args.Get<int>(\"viewers\")"), P("cuetra", "Say, Step, Log, Stop, Simulated"),
        P("StepFailed", "thrown when a step called with cuetra.Step fails"), P("StopRecipe", "thrown by cuetra.Stop()"),
        .. ("var if else for foreach while do switch case default break continue return try catch finally throw new using await async true false null "
            + "string int long double bool decimal object void static in is as out ref const").Split(' ').Select(K),
        P("Console", "Console.WriteLine writes to Activity"), P("Math", "Max, Min, Round..."), P("String", "Join, IsNullOrEmpty..."),
        P("DateTime", "Now, UtcNow, Today"), P("TimeSpan", "FromSeconds, FromMinutes"), P("Convert", "ToInt32, ToDouble..."),
        P("Random", "Random.Shared.Next(1, 7)"), P("File", "ReadAllText, WriteAllText..."), P("Path", "Combine, GetFileName"),
        P("Task", "Task.Delay(ms)"), P("List", "new List<string>()"), P("Dictionary", "new Dictionary<string, int>()"),
        P("HttpClient", "new HttpClient() to call a website"), P("Regex", "patterns in text"), P("Exception", "the base of most errors"),
    ];

    static readonly Dictionary<string, CompletionItem[]> CSharpMembers = new(StringComparer.Ordinal)
    {
        ["cuetra"] = new[]
        {
            F("Say", "Say(text): sends a chat message"), F("Step", "Step(kind, settings): runs any Cuetra step"),
            F("Log", "Log(text): writes a line to Activity"), F("Stop", "Stop(): ends the recipe here", "Stop()"),
            F("Get", "Get<T>(name, fallback): a variable as T", "Get<"), F("Set", "Set(name, value): sets a variable"),
            P("Simulated", "true in a test run"), P("Recipe", "the recipe's name"), P("Version", "the script contract version"),
        },
        ["args"] = new[]
        {
            F("Get", "Get<T>(name, fallback): the variable as int, double, bool, string...", "Get<"), F("ContainsKey", "ContainsKey(name)"),
            F("Remove", "Remove(name): removes a variable"), F("TryGetValue", "TryGetValue(name, out var value)"), P("Keys", "all variable names"), P("Count", "how many variables"),
        },
        ["Console"] = new[] { F("WriteLine", "writes a line to Activity"), F("Write", "writes text; the line goes to Activity when it ends") },
        ["Math"] = new[] { F("Max", "the larger"), F("Min", "the smaller"), F("Abs", "without the minus sign"), F("Round", "round a number"), F("Floor", "round down"), F("Ceiling", "round up"), F("Pow", "power"), F("Sqrt", "square root"), F("Clamp", "Clamp(value, min, max)") },
        ["string"] = new[] { F("Join", "Join(separator, items)"), F("IsNullOrEmpty", "no text at all"), F("IsNullOrWhiteSpace", "no text but spaces"), F("Format", "Format(\"{0}\", value)"), P("Empty", "\"\"") },
        ["String"] = new[] { F("Join", "Join(separator, items)"), F("IsNullOrEmpty", "no text at all"), F("IsNullOrWhiteSpace", "no text but spaces"), F("Format", "Format(\"{0}\", value)"), P("Empty", "\"\"") },
        ["DateTime"] = new[] { P("Now", "the time on this PC"), P("UtcNow", "the time in UTC"), P("Today", "today, at midnight"), F("Parse", "Parse(text)") },
        ["TimeSpan"] = new[] { F("FromSeconds", "FromSeconds(n)"), F("FromMinutes", "FromMinutes(n)"), F("FromHours", "FromHours(n)"), F("FromMilliseconds", "FromMilliseconds(n)") },
        ["Convert"] = new[] { F("ToInt32", "to a whole number"), F("ToInt64", "to a long whole number"), F("ToDouble", "to a decimal number"), F("ToBoolean", "to true or false"), F("ToString", "to text") },
        ["Random"] = new[] { P("Shared", "Random.Shared.Next(1, 7)") },
        ["Shared"] = new[] { F("Next", "Next(min, maxExclusive)"), F("NextDouble", "a number from 0 to 1", "NextDouble()") },
        ["File"] = new[] { F("ReadAllText", "ReadAllText(path)"), F("WriteAllText", "WriteAllText(path, text)"), F("AppendAllText", "AppendAllText(path, text)"), F("Exists", "Exists(path)"), F("ReadAllLines", "ReadAllLines(path)") },
        ["Path"] = new[] { F("Combine", "Combine(folder, name)"), F("GetFileName", "GetFileName(path)"), F("GetExtension", "GetExtension(path)") },
        ["Task"] = new[] { F("Delay", "await Task.Delay(ms)"), F("Run", "Run(() => ...)"), F("WhenAll", "WhenAll(tasks)") },
    };
}
