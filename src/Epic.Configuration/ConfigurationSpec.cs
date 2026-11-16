namespace Epic.Configuration;

/// <summary>Describes an owner page without exposing its implementation or credentials.</summary>
public sealed record ConfigurationSpec(string Id, string Title, string ReadAction, string SaveAction, ConfigurationField[] Fields);

/// <summary>Lets the shared form render the owner field controls and constraints.</summary>
public sealed record ConfigurationField(string Id, string Label, string Editor, bool ReadOnly = false, int? MaximumLength = null);
