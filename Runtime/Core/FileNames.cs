using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Nerdova.Blackbox.Core
{
    // Expands patterns such as "BETA-{date}-{time}-{projectName}" into file names. Custom tokens win over built-in ones.
    internal static class FileNames
    {
        public const string DefaultPattern = "{date}_{time}";

        private static readonly Regex Token = new(@"\{([^{}]+)\}");

        private static readonly Dictionary<string, Func<DateTime, string>> BuiltIn = new(StringComparer.OrdinalIgnoreCase)
        {
            ["date"] = now => now.ToString("yyyy-MM-dd"),
            ["time"] = now => now.ToString("HH-mm-ss"),
            ["projectName"] = _ => Application.productName,
            ["scene"] = _ => SceneManager.GetActiveScene().name,
            ["version"] = _ => Application.version,
        };

        public static Dictionary<string, Func<string>> Custom { get; } = new(StringComparer.OrdinalIgnoreCase);

        public static IEnumerable<string> TokenNames => BuiltIn.Keys.Concat(Custom.Keys).Distinct(StringComparer.OrdinalIgnoreCase);

        public static string Expand(string pattern) => Expand(pattern, DateTime.Now);

        // Unknown tokens stay as written, so a typo shows in the name instead of vanishing.
        public static string Expand(string pattern, DateTime now)
        {
            var name = Token.Replace(pattern ?? string.Empty, match => Resolve(match.Groups[1].Value, now) ?? match.Value);
            foreach (var invalid in Path.GetInvalidFileNameChars())
                name = name.Replace(invalid, '_');
            name = name.Trim().TrimEnd('.');
            return name.Length > 0 || pattern == DefaultPattern ? name : Expand(DefaultPattern, now);
        }

        // Patterns without {time} would overwrite earlier files, so later ones get -2, -3 and so on.
        public static string Unique(string directory, string name, string extension)
        {
            var candidate = name;
            for (var i = 2; File.Exists(Path.Combine(directory, candidate + extension)); i++)
                candidate = $"{name}-{i}";
            return candidate;
        }

        private static string Resolve(string token, DateTime now)
        {
            if (Custom.TryGetValue(token, out var custom))
            {
                try
                {
                    return custom() ?? string.Empty;
                }
                catch (Exception exception)
                {
                    Debug.LogWarning($"Blackbox file name token {{{token}}} threw: {exception.Message}");
                    return null;
                }
            }

            return BuiltIn.TryGetValue(token, out var builtIn) ? builtIn(now) : null;
        }
    }
}
