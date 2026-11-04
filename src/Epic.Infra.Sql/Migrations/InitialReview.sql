CREATE TABLE epic_workspaces (
    id TEXT NOT NULL PRIMARY KEY,
    organization_id TEXT NOT NULL,
    code TEXT NOT NULL,
    name TEXT NOT NULL,
    UNIQUE (organization_id, code),
    UNIQUE (id, organization_id)
);
CREATE TABLE epic_repositories (
    id TEXT NOT NULL PRIMARY KEY,
    organization_id TEXT NOT NULL,
    origin TEXT NOT NULL CHECK (origin IN ('Unknown', 'Local', 'GitHub', 'AzureDevOps')),
    legacy_key TEXT,
    short_name TEXT,
    UNIQUE (organization_id, legacy_key),
    UNIQUE (id, organization_id)
);
CREATE TABLE epic_workspace_repositories (
    repository_id TEXT NOT NULL PRIMARY KEY,
    workspace_id TEXT NOT NULL,
    organization_id TEXT NOT NULL,
    checkout_name TEXT NOT NULL,
    checkout_name_key TEXT NOT NULL,
    checkout_path TEXT,
    UNIQUE (workspace_id, checkout_name_key),
    FOREIGN KEY (repository_id, organization_id) REFERENCES epic_repositories (id, organization_id),
    FOREIGN KEY (workspace_id, organization_id) REFERENCES epic_workspaces (id, organization_id)
);
CREATE TABLE epic_provider_connections (
    id TEXT NOT NULL PRIMARY KEY,
    organization_id TEXT NOT NULL,
    provider TEXT NOT NULL CHECK (provider IN ('GitHub', 'AzureDevOps')),
    service_url TEXT NOT NULL,
    UNIQUE (organization_id, provider, service_url),
    UNIQUE (id, organization_id)
);
CREATE TABLE epic_repository_remotes (
    repository_id TEXT NOT NULL,
    ordinal INTEGER NOT NULL CHECK (ordinal >= 0),
    organization_id TEXT NOT NULL,
    clone_url TEXT NOT NULL,
    connection_id TEXT,
    repository_locator TEXT,
    PRIMARY KEY (repository_id, ordinal),
    CHECK ((connection_id IS NULL) = (repository_locator IS NULL)),
    FOREIGN KEY (repository_id, organization_id) REFERENCES epic_repositories (id, organization_id),
    FOREIGN KEY (connection_id, organization_id) REFERENCES epic_provider_connections (id, organization_id)
);

CREATE TABLE finding_display_numbers (
    number INTEGER PRIMARY KEY AUTOINCREMENT,
    finding_id TEXT NOT NULL UNIQUE REFERENCES findings(finding_id) ON DELETE CASCADE
);
CREATE TRIGGER assign_finding_display_number AFTER INSERT ON findings
BEGIN
    INSERT INTO finding_display_numbers (finding_id) VALUES (NEW.finding_id);
END;

CREATE TABLE imported_flags (
    id TEXT NOT NULL PRIMARY KEY,
    repository_key TEXT NOT NULL,
    pull_request_reference TEXT NOT NULL,
    status TEXT NOT NULL CHECK (status IN ('Raised', 'Accepted', 'Dismissed')),
    title TEXT NOT NULL,
    description TEXT NOT NULL,
    severity TEXT NOT NULL,
    raised_by TEXT NOT NULL,
    raised_at TEXT NOT NULL,
    updated_at TEXT NOT NULL,
    decided_at TEXT,
    finding_id TEXT UNIQUE REFERENCES findings(finding_id),
    evidence_json TEXT NOT NULL,
    source_json TEXT NOT NULL,
    report_bytes BLOB NOT NULL,
    CHECK ((status = 'Accepted') = (finding_id IS NOT NULL)),
    FOREIGN KEY (repository_key, pull_request_reference) REFERENCES pull_requests(repository_key, reference)
);

CREATE TABLE flag_display_numbers (
    number INTEGER PRIMARY KEY AUTOINCREMENT,
    flag_id TEXT NOT NULL UNIQUE REFERENCES imported_flags(id) ON DELETE CASCADE
);
CREATE TRIGGER assign_flag_display_number AFTER INSERT ON imported_flags
BEGIN
    INSERT INTO flag_display_numbers (flag_id) VALUES (NEW.id);
END;

CREATE TABLE flag_review_decisions (
    flag_id TEXT NOT NULL PRIMARY KEY REFERENCES imported_flags(id),
    decided_by TEXT NOT NULL
);
