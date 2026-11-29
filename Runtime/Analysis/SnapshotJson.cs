using System.Linq;
using System.Text;

namespace Nerdova.Blackbox.Analysis
{
    // A capture as JSON for reading, diffing in a code review or scripting: one entry per object, every captured value as
    // text under "Component.field". Built from the same flattened values the reports use, so it needs no scene.
    internal static class SnapshotJson
    {
        public static string Write(Snapshot snapshot)
        {
            var json = new StringBuilder();
            json.Append("{\n  \"name\": ").Append(Quote(snapshot.Name)).Append(",\n  \"objects\": [");
            var objects = SnapshotFlattener.Flatten(snapshot).Values.GroupBy(value => value.ObjectKey).ToList();
            for (var i = 0; i < objects.Count; i++)
            {
                var values = objects[i].ToList();
                json.Append(i == 0 ? "\n" : ",\n")
                    .Append("    {\n      \"key\": ").Append(Quote(objects[i].Key.ToString()))
                    .Append(",\n      \"name\": ").Append(Quote(values[0].ObjectName))
                    .Append(",\n      \"values\": {");
                for (var j = 0; j < values.Count; j++)
                    json.Append(j == 0 ? "\n" : ",\n").Append("        ").Append(Quote($"{values[j].Component}.{values[j].Field}")).Append(": ").Append(Quote(values[j].Text));
                json.Append("\n      }\n    }");
            }

            return json.Append("\n  ]\n}\n").ToString();
        }

        private static string Quote(string text)
        {
            var quoted = new StringBuilder("\"");
            foreach (var character in text ?? string.Empty)
                quoted.Append(character switch
                {
                    '"' => "\\\"",
                    '\\' => "\\\\",
                    '\n' => "\\n",
                    '\r' => "\\r",
                    '\t' => "\\t",
                    < ' ' => $"\\u{(int)character:x4}",
                    _ => character.ToString(),
                });
            return quoted.Append('"').ToString();
        }
    }
}
