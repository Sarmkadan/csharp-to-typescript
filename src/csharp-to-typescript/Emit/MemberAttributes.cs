using System;
using System.Globalization;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace CSharpToTypeScript.Emit;

/// <summary>
/// Reads the member attributes that decide whether and under which name a member appears in the JSON contract.
/// Shared by the emitter and the transitive export collector, so both agree on which members exist in the output.
/// Attributes are matched by full metadata name, so the generator does not reference System.Text.Json.
/// </summary>
internal static class MemberAttributes
{
    private const string TypeScriptIgnoreFullName = "CSharpToTypeScript.TypeScriptIgnoreAttribute";
    private const string JsonIgnoreFullName = "System.Text.Json.Serialization.JsonIgnoreAttribute";
    private const string JsonPropertyNameFullName = "System.Text.Json.Serialization.JsonPropertyNameAttribute";

    // Value of JsonIgnoreCondition.Always. The enum is compared by its underlying value because Roslyn exposes
    // enum constants as their integral value and the generator must not reference System.Text.Json.
    private const long JsonIgnoreConditionAlways = 1;

    /// <summary>
    /// True when the member must be left out of the output: it carries <c>[TypeScriptIgnore]</c>, or
    /// <c>[JsonIgnore]</c> with no <c>Condition</c> or <c>Condition = JsonIgnoreCondition.Always</c>.
    /// Members that are only ignored for some values (<c>WhenWritingNull</c>, <c>WhenWritingDefault</c>) are kept.
    /// </summary>
    /// <param name="member">Property or field symbol.</param>
    public static bool IsExcluded(ISymbol member) =>
        IsTypeScriptIgnored(member) || IsJsonIgnoredAlways(member);

    /// <summary>True when the member carries <c>[TypeScriptIgnore]</c>.</summary>
    /// <param name="member">Symbol to inspect.</param>
    public static bool IsTypeScriptIgnored(ISymbol member) =>
        FindAttribute(member, TypeScriptIgnoreFullName) is not null;

    /// <summary>
    /// Returns the wire name given by <c>[JsonPropertyName]</c>, used verbatim, or <c>null</c> when the attribute is absent
    /// or its name is <c>null</c> or empty. A <c>null</c> result means the naming policy decides the name.
    /// </summary>
    /// <param name="member">Property or field symbol.</param>
    public static string? WireName(ISymbol member)
    {
        var attribute = FindAttribute(member, JsonPropertyNameFullName);
        if (attribute is null || attribute.ConstructorArguments.Length == 0)
        {
            return null;
        }

        var name = attribute.ConstructorArguments[0].Value as string;
        return string.IsNullOrEmpty(name) ? null : name;
    }

    private static bool IsJsonIgnoredAlways(ISymbol member)
    {
        var attribute = FindAttribute(member, JsonIgnoreFullName);
        if (attribute is null)
        {
            return false;
        }

        // Without a Condition argument the attribute ignores the member unconditionally.
        var condition = attribute.NamedArguments
            .Where(argument => argument.Key == "Condition")
            .Select(argument => argument.Value.Value)
            .FirstOrDefault();

        return condition is null || Convert.ToInt64(condition, CultureInfo.InvariantCulture) == JsonIgnoreConditionAlways;
    }

    private static AttributeData? FindAttribute(ISymbol member, string fullName) =>
        member.GetAttributes().FirstOrDefault(data => data.AttributeClass?.ToDisplayString() == fullName);
}
