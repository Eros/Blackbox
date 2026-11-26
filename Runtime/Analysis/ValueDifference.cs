namespace Nerdova.Blackbox.Analysis
{
    internal readonly struct ValueDifference
    {
        public ValueDifference(string objectName, string field, string expected, string actual)
        {
            ObjectName = objectName;
            Field = field;
            Expected = expected;
            Actual = actual;
        }

        public string ObjectName { get; }

        // Component and field, such as "Walker.hits".
        public string Field { get; }

        public string Expected { get; }

        public string Actual { get; }

        public override string ToString() => Field.Length == 0 ? $"{ObjectName}: {Actual}" : $"{ObjectName} {Field}: expected {Expected}, was {Actual}";
    }
}
