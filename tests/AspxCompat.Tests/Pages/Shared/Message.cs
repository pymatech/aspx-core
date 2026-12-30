namespace FixtureSupport
{
    public static class Message
    {
        public static string Format(string value) => new AspxCompat.Tests.Decoration().Prefix + value;
    }
}
