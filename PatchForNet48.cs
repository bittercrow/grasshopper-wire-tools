
#if NET48

namespace System.Runtime.CompilerServices
{
    // Workaround to support C# 9.0 'init' properties on .NET Framework 4.8 (Rhino 7).
    public static class IsExternalInit { }
}

namespace System
{
    // Workaround to support .NET Core+ 'Contains(string, StringComparison)' on .NET Framework 4.8.
    public static class StringExtensions
    {
        public static bool Contains(this string source, string value, StringComparison comparisonType)
        {
            if (source == null) return false;
            if (string.IsNullOrEmpty(value)) return true;

            return source.IndexOf(value, comparisonType) >= 0;
        }
    }
}
#endif