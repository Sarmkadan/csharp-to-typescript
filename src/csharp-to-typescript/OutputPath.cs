using System;
using System.IO;

namespace CSharpToTypeScript;

/// <summary>
/// Validation and normalisation of output file paths, shared by the global <c>CSharpToTypeScript_OutputFile</c>
/// option and the per-type <c>[TypeScriptExport(OutputFile = ...)]</c> argument so both spell the same file identically.
/// </summary>
internal static class OutputPath
{
    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="value"/> is non-null and, once normalised by <see cref="Normalize"/>,
    /// is non-empty and contains no character from <see cref="Path.GetInvalidPathChars"/>. A value that is only white space
    /// or only <c>./</c> is therefore invalid.
    /// </summary>
    internal static bool IsValid(string? value)
    {
        if (value is null)
        {
            return false;
        }

        var normalized = Normalize(value);
        return normalized.Length > 0 && normalized.IndexOfAny(Path.GetInvalidPathChars()) < 0;
    }

    /// <summary>
    /// Trims surrounding white space, turns <c>\</c> into <c>/</c>, collapses repeated <c>/</c> and strips leading <c>./</c>
    /// segments. Rooted paths and <c>..</c> segments are kept as written. Does not validate the result.
    /// </summary>
    /// <param name="value">Path as written by the user; must not be <see langword="null"/>.</param>
    internal static string Normalize(string value)
    {
        var path = value.Trim().Replace('\\', '/');

        while (path.IndexOf("//", StringComparison.Ordinal) >= 0)
        {
            path = path.Replace("//", "/");
        }

        while (path.StartsWith("./", StringComparison.Ordinal))
        {
            path = path.Substring(2);
        }

        return path;
    }
}
