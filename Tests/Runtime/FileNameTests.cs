using System;
using System.IO;
using Nerdova.Blackbox.Core;
using NUnit.Framework;
using UnityEngine;

namespace Nerdova.Blackbox.Tests
{
    public class FileNameTests
    {
        private static readonly DateTime Now = new(2026, 11, 25, 9, 5, 7);

        [TearDown]
        public void TearDown()
        {
            Blackbox.RemoveFileNameToken("build");
            Blackbox.RemoveFileNameToken("date");
        }

        [Test]
        public void PatternReplacesBuiltInAndCustomTokens()
        {
            Blackbox.SetFileNameToken("build", () => "b42");

            var name = FileNames.Expand("BETA-{date}-{time}-{projectName}-{BUILD}", Now);

            Assert.AreEqual($"BETA-2026-11-25-09-05-07-{Application.productName}-b42", name);
        }

        [Test]
        public void CustomTokensOverrideBuiltInOnes()
        {
            Blackbox.SetFileNameToken("date", () => "today");

            Assert.AreEqual("today", FileNames.Expand("{date}", Now));
        }

        [Test]
        public void UnknownTokensStayAndInvalidCharactersAreReplaced()
        {
            Assert.AreEqual("run-{missing}-a_b", FileNames.Expand("run-{missing}-a/b", Now));
        }

        [Test]
        public void EmptyPatternFallsBackToTheDefault()
        {
            Assert.AreEqual("2026-11-25_09-05-07", FileNames.Expand("  ", Now));
        }

        [Test]
        public void ExistingFilesAreNotOverwritten()
        {
            var directory = Path.Combine(Path.GetTempPath(), "BlackboxFileNameTests");
            Directory.CreateDirectory(directory);
            try
            {
                File.WriteAllText(Path.Combine(directory, "quick.snap"), string.Empty);
                File.WriteAllText(Path.Combine(directory, "quick-2.snap"), string.Empty);

                Assert.AreEqual("quick-3", FileNames.Unique(directory, "quick", ".snap"));
                Assert.AreEqual("quick", FileNames.Unique(directory, "quick", ".bbrec"));
            }
            finally
            {
                Directory.Delete(directory, true);
            }
        }
    }
}
