namespace Epic.Modules.Designer;

/// <summary>
/// Names the person on whose behalf this host records implementation assessments.
/// </summary>
/// <remarks>
/// The name is recorded as attribution and is part of the fingerprint of a recorded update. It is supplied
/// by the host and is not authenticated by Designer.
/// </remarks>
public interface IAssessmentActor
{
    /// <summary>
    /// The nonblank name recorded with an assessment.
    /// </summary>
    /// <value>The attribution of the assessing actor.</value>
    string Name { get; }
}

/// <summary>
/// Attributes assessments to the operating system account that runs the host.
/// </summary>
/// <remarks>
/// This suits a host that one person starts for themselves. A host that runs under a service account must
/// register another <see cref="IAssessmentActor"/>.
/// </remarks>
internal sealed class HostAccountAssessmentActor : IAssessmentActor
{
    /// <inheritdoc />
    public string Name => Environment.UserName;
}
