using System.Linq;
using NUnit.Framework;

namespace Nerdova.Blackbox
{
    /// <summary>Assertions over captured game state, for tests that load Blackbox captures as fixtures.</summary>
    public static class BlackboxAssert
    {
        private const int ListedDifferences = 20;

        /// <summary>
        /// Fails unless every value in the capture matches the live scene. Floating-point values match within
        /// <paramref name="tolerance"/>, relative to their size. Objects that are live but not in the capture are ignored.
        /// </summary>
        public static void Matches(Snapshot expected, float tolerance = 0.001f)
        {
            var failure = MatchFailure(expected, tolerance);
            if (failure != null)
                Assert.Fail(failure);
        }

        /// <inheritdoc cref="Matches(Snapshot, float)"/>
        public static void Matches(string path, float tolerance = 0.001f) => Matches(Snapshot.Load(Blackbox.ResolvePath(path)), tolerance);

        internal static string MatchFailure(Snapshot expected, float tolerance)
        {
            var differences = SnapshotDiff.Differences(expected, SnapshotCapture.Capture("live", Blackbox.Filter, out _), tolerance);
            if (differences.Count == 0)
                return null;

            var listed = string.Join("\n", differences.Take(ListedDifferences).Select(difference => "  " + difference));
            var more = differences.Count > ListedDifferences ? $"\n  ...and {differences.Count - ListedDifferences} more" : string.Empty;
            return $"Live state differs from '{expected.Name}' in {differences.Count} value{(differences.Count == 1 ? string.Empty : "s")}:\n{listed}{more}";
        }
    }
}
