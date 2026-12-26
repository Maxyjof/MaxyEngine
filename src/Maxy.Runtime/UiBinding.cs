namespace Maxy.Runtime;

/// <summary>Generate a typed BindUI method on a partial class. Nullable members are optional.</summary>
[AttributeUsage(AttributeTargets.Field | AttributeTargets.Property, Inherited = false)]
public sealed class BindUIAttribute(string? id = null) : Attribute
{
    /// <summary>Use the member name if no ID was supplied.</summary>
    public string? Id { get; } = id;
}
