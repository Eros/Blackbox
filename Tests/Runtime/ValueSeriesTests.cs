using Nerdova.Blackbox.Analysis;
using NUnit.Framework;
using UnityEngine;

namespace Nerdova.Blackbox.Tests
{
    public class ValueSeriesTests
    {
        [Test]
        public void NumbersComeFromFloatsVectorsIntegersAndBooleans()
        {
            Assert.IsTrue(ValueSeries.TryNumber(Value("(1, 2, 3)", new[] { 1f, 2f, 3f }), 1, out var y));
            Assert.AreEqual(2f, y);
            Assert.IsFalse(ValueSeries.TryNumber(Value("(1, 2, 3)", new[] { 1f, 2f, 3f }), 3, out _), "no fourth axis");
            Assert.IsTrue(ValueSeries.TryNumber(Value("42", null), 0, out var integer));
            Assert.AreEqual(42f, integer);
            Assert.IsTrue(ValueSeries.TryNumber(Value("true", null), 0, out var flag));
            Assert.AreEqual(1f, flag);
            Assert.IsFalse(ValueSeries.TryNumber(Value("Walking", null), 0, out _), "enum names and text are not graphed");
        }

        [Test]
        public void SummaryFindsMinMaxAndTheFirstSharpChange()
        {
            var draining = new[] { (10, 10f), (20, 9.5f), (30, 9f), (40, 8.5f) };
            Assert.AreEqual((8.5f, 10f, -1), ValueSeries.Summarize(draining), "a steady drain has no sharp change");

            var hit = new[] { (10, 10f), (20, 9.5f), (30, 9f), (40, 2f), (50, 1.5f), (60, 1f), (70, 0.5f) };
            var (min, max, sharp) = ValueSeries.Summarize(hit);
            Assert.AreEqual(0.5f, min);
            Assert.AreEqual(10f, max);
            Assert.AreEqual(40, sharp, "the hit, not the drain around it");

            Assert.AreEqual(50, ValueSeries.Summarize(new[] { (10, 1f), (20, 1f), (30, 1f), (40, float.NaN), (50, 5f) }).SharpChangeFrame, "a jump across a NaN sample still counts");
        }

        private static FlatValue Value(string text, float[] numbers) => new(new Hash128(1, 2, 3, 4), "Walker", "Walker", "field", text, numbers, false);
    }
}
