#if !NET
namespace System.Diagnostics.CodeAnalysis;

// The attribute exists on net10.0 but not on net472 or netstandard2.0; the compiler of the caller
// only needs its name, so this internal copy marks the same members on those targets.
[AttributeUsage(AttributeTargets.Assembly | AttributeTargets.Module | AttributeTargets.Class | AttributeTargets.Struct | AttributeTargets.Enum | AttributeTargets.Constructor | AttributeTargets.Method | AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Event | AttributeTargets.Interface | AttributeTargets.Delegate, Inherited = false)]
internal sealed class ExperimentalAttribute(string diagnosticId) : Attribute
{
    public string DiagnosticId { get; } = diagnosticId;

    public string? UrlFormat { get; set; }

    public string? Message { get; set; }
}
#endif
