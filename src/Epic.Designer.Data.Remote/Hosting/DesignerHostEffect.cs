namespace Epic.Designer.Data.Remote.Hosting;

/// <summary>
/// One thing that a typed request made or changed, as its receipt names it.
/// </summary>
/// <param name="Kind">What happened to it, such as <c>created</c> or <c>revised</c>.</param>
/// <param name="Address">Address of the thing.</param>
/// <param name="Name">Tells a child without an address of its own apart, such as the step of a requirement link; or <see langword="null"/>.</param>
internal sealed record DesignerHostEffect(string Kind, string Address, string? Name = null);
