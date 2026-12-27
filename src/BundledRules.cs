using System;
using System.IO;
using System.Text.Json;

namespace IfYouGazeLongIntoAbyss3;

public static class BundledRules
{
    private const string FileName = "default-rules.json";
    internal static JsonElement BuiltIn { get; } = ReadBuiltIn();

    private static JsonElement ReadBuiltIn()
    {
        using Stream stream = typeof(BundledRules).Assembly.GetManifestResourceStream(FileName)!;
        return JsonSerializer.Deserialize<JsonElement>(stream);
    }

    // Keep the distributable snapshot separate from editable data, including on upgrades.
    public static void InstallMissing(string pluginDirectory, string dataDirectory, Action<string>? logWarning = null)
    {
        string path = Path.Combine(pluginDirectory, FileName);
        JsonElement bundle = BuiltIn;
        if (File.Exists(path))
        {
            try
            {
                bundle = JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(path));
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
            {
                logWarning?.Invoke($"[Rules] Failed to read {path}, using built-in rules: {ex.Message}");
            }
        }

        Install("abyssSl", "abyss-sl-rules.json");
        Install("codePolicy", "abyss-code-policy.json");
        if (!File.Exists(Path.Combine(dataDirectory, "general-sl-condition.json")))
        {
            Install("generalSl", "general-sl-rules.json");
        }

        void Install(string key, string file)
        {
            string target = Path.Combine(dataDirectory, file);
            if (File.Exists(target)) return;

            if (bundle.ValueKind != JsonValueKind.Object || !bundle.TryGetProperty(key, out JsonElement rules) ||
                !HasExpectedSchema(key, rules))
            {
                logWarning?.Invoke($"[Rules] Invalid {key} in {path}, using built-in rules.");
                rules = BuiltIn.GetProperty(key);
            }

            try
            {
                Directory.CreateDirectory(dataDirectory);
                WriteNewFile(target, rules.GetRawText());
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                logWarning?.Invoke($"[Rules] Failed to install {target}: {ex.Message}");
            }
        }
    }

    private static bool HasExpectedSchema(string key, JsonElement rules)
    {
        if (rules.ValueKind != JsonValueKind.Object || !rules.TryGetProperty("schemaVersion", out var schema) ||
            schema.ValueKind != JsonValueKind.Number || !schema.TryGetInt32(out int version))
            return false;

        bool Has(string field, JsonValueKind kind = JsonValueKind.Array) =>
            rules.TryGetProperty(field, out var value) && value.ValueKind == kind;

        return key switch
        {
            "abyssSl" => version == 1 && Has("nether1") && Has("nether2"),
            "codePolicy" => version == 1 && Has("profiles", JsonValueKind.Object) && Has("presets"),
            "generalSl" => version == 2 && Has("rules"),
            _ => false
        };
    }

    private static void WriteNewFile(string target, string json)
    {
        string temp = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, json);
            File.Move(temp, target, overwrite: false);
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }
}
