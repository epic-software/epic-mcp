namespace Epic.Configuration;

/// <summary>
/// Identifies an unavailable settings page or an edit that violates an owner's rules.
/// </summary>
public sealed class ConfigurationRequestException(string message, Exception? innerException = null)
    : ArgumentException(message, innerException);
