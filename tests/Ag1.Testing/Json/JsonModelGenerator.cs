namespace Ag1.Testing.Json;

/// <summary>Builds random <see cref="JsonModel"/> trees from a seed; the same seed always yields the same tree.</summary>
public static class JsonModelGenerator
{
    private static readonly string[] NumberTokens =
    [
        "0", "-0", "1", "-1", "1.0", "1e0", "1E+2", "-12.5e-3", "0.1", "123456789012345678901234567890", "4.2E-7", "9007199254740993",
    ];

    private static readonly string[] Fragments =
    [
        "a", "b", "z", "A", "_", "0", " ", "key", "\"", "\\", "/", "\b", "\t", "\n", "\f", "\r", "\u0000", "\u001f", "\u007f",
        "\u00e9", "\u2028", "\ue000", "\uffff", "\ud83d\ude00", "\ud800\udc00",
    ];

    /// <summary>Generates a tree no deeper than <paramref name="maxDepth"/>.</summary>
    public static JsonModel Generate(SeededRandomSource random, int maxDepth = 5)
    {
        int kind = random.NextInt(maxDepth <= 0 ? 4 : 7);
        return kind switch
        {
            0 => new JsonNullModel(),
            1 => new JsonBooleanModel(random.Chance(1, 2)),
            2 => new JsonNumberModel(random.Pick(NumberTokens)),
            3 => new JsonTextModel(GenerateText(random)),
            4 => new JsonArrayModel(GenerateItems(random, maxDepth - 1)),
            _ => new JsonObjectModel(GenerateMembers(random, maxDepth - 1)),
        };
    }

    /// <summary>Generates a string from a palette that exercises every escaping rule.</summary>
    public static string GenerateText(SeededRandomSource random)
    {
        int count = random.NextInt(6);
        return string.Concat(Enumerable.Range(0, count).Select(_ => random.Pick(Fragments)));
    }

    private static List<JsonModel> GenerateItems(SeededRandomSource random, int maxDepth)
    {
        int count = random.NextInt(5);
        var items = new List<JsonModel>(count);
        for (int i = 0; i < count; i++)
        {
            items.Add(Generate(random, maxDepth));
        }

        return items;
    }

    private static List<KeyValuePair<string, JsonModel>> GenerateMembers(SeededRandomSource random, int maxDepth)
    {
        int count = random.NextInt(6);
        var names = new HashSet<string>(StringComparer.Ordinal);
        var members = new List<KeyValuePair<string, JsonModel>>(count);
        for (int i = 0; i < count; i++)
        {
            string name = GenerateText(random);
            if (names.Add(name))
            {
                members.Add(new KeyValuePair<string, JsonModel>(name, Generate(random, maxDepth)));
            }
        }

        return members;
    }
}
