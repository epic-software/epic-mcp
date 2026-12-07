namespace Epic.Designer.Contracts;

/// <summary>
/// Reports how far a Designer operation that reads a hosted provider has come, so a caller is not left waiting in
/// silence while the provider answers.
/// </summary>
/// <param name="Completed">Stages finished so far, from 0 to <paramref name="Total"/>.</param>
/// <param name="Total">Stages the operation has in all.</param>
/// <param name="Message">What the operation does next, or what it finished at the last stage, in words a person reads.</param>
public sealed record DesignerProgress(int Completed, int Total, string Message);
