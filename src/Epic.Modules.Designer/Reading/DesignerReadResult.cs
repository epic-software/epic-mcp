using System.ComponentModel;
using System.Text.Json.Serialization;

namespace Epic.Modules.Designer.Reading;

/// <summary>
/// Declares the members every result of <c>designer_read</c> has, for its output schema.
/// </summary>
/// <remarks>
/// The other members depend on the address: they are the members that the earlier tool for the same data returns,
/// and every item among them carries its own address. No result is built from this record; it states the contract
/// that all of them share.
/// </remarks>
/// <param name="Address">The address that was read.</param>
/// <param name="Next">The cursor of the page that follows, absent on the last page and on an item.</param>
internal sealed record DesignerReadResult(
    [property: Description("The address that was read. The other members depend on what it names, and every item among them has its own address.")] string Address,
    [property: Description("Only on a page of a list: pass it as cursor with the same address to read the page that follows. Absent on the last page.")]
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Next = null);
