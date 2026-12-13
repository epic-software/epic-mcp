namespace Epic.Infra.Hosted.SignIn.Flow;

/// <summary>
/// Says in words of local Epic why an authorization server refused a sign-in.
/// </summary>
/// <remarks>
/// An authorization server, or a proxy in front of it, can repeat what it was sent: the code, the verifier, the state or
/// a token. Nothing tells such a value from other text, so no text of an answer is shown. An error code is compared with
/// those of RFC 6749 (sections 4.1.2.1 and 5.2) and of OpenID Connect Core (section 3.1.2.6), and what the person reads
/// is the text that stands here for it. For any other code the person reads that local Epic does not know it, without
/// the code. The description that can come with a code (<c>error_description</c>) is not read.
/// </remarks>
internal static class RefusalWords
{
    /// <summary>
    /// Gives the reason for a person, as one or more sentences that go on after a colon.
    /// </summary>
    /// <param name="error">The error code of the answer, if it has one.</param>
    /// <returns>The reason. It holds nothing of an answer but a code that the standards define.</returns>
    internal static string Of(string? error) => error switch
    {
        null or "" => "it gave no reason.",
        "access_denied" => "access was denied, at the sign-in page or by a rule of the authorization server (access_denied).",
        "invalid_grant" => "the code of this sign-in is not valid, or no longer (invalid_grant). Start the sign-in again.",
        "invalid_client" => "it does not accept the client ID (invalid_client). Ask the operator of the host for the client ID of local Epic.",
        "unauthorized_client" => "it does not let this client ID sign in this way (unauthorized_client). Ask the operator of the host.",
        "invalid_scope" => "it does not give the access that the host asks for (invalid_scope). Ask the operator of the host.",
        "consent_required" => "it needs consent that was not given (consent_required). An administrator may have to give it.",
        "login_required" => "it needs the person to sign in there first (login_required). Start the sign-in again.",
        "interaction_required" => "it needs a step that only the person can take (interaction_required). Start the sign-in again.",
        "account_selection_required" => "it needs the person to choose an account (account_selection_required). Start the sign-in again.",
        "invalid_request" => "it does not accept the request of local Epic (invalid_request). Ask the operator of the host.",
        "unsupported_grant_type" => "it does not offer the sign-in that local Epic uses (unsupported_grant_type).",
        "unsupported_response_type" => "it does not offer the sign-in that local Epic uses (unsupported_response_type).",
        "server_error" => "it failed (server_error). Try again later.",
        "temporarily_unavailable" => "it cannot sign anybody in now (temporarily_unavailable). Try again later.",
        _ => "it gave a reason that local Epic does not know. The text is not shown, because it can repeat a secret of the sign-in."
    };
}
