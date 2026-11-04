CREATE TABLE index_catalog (
    workspace_id TEXT NOT NULL REFERENCES epic_workspaces(id),
    short_key TEXT NOT NULL, title TEXT NOT NULL, description TEXT NOT NULL,
    PRIMARY KEY (workspace_id, short_key)
);
CREATE TABLE index_folders (
    id TEXT NOT NULL PRIMARY KEY, workspace_id TEXT NOT NULL, index_key TEXT NOT NULL,
    name TEXT NOT NULL, name_key TEXT NOT NULL,
    FOREIGN KEY (workspace_id, index_key) REFERENCES index_catalog(workspace_id, short_key),
    UNIQUE (workspace_id, index_key, name_key), UNIQUE (workspace_id, index_key, id)
);
CREATE TABLE index_documents (
    workspace_id TEXT NOT NULL, index_key TEXT NOT NULL, folder_id TEXT NOT NULL,
    id TEXT NOT NULL, original_file_name TEXT NOT NULL, file_name_key TEXT NOT NULL,
    title TEXT NOT NULL, description TEXT NOT NULL, size INTEGER NOT NULL, digest TEXT NOT NULL,
    ready INTEGER NOT NULL DEFAULT 0 CHECK (ready IN (0, 1)),
    PRIMARY KEY (workspace_id, index_key, id), UNIQUE (folder_id, file_name_key),
    FOREIGN KEY (workspace_id, index_key, folder_id) REFERENCES index_folders(workspace_id, index_key, id)
);
CREATE TABLE index_summary_requests (
    workspace_id TEXT NOT NULL, index_key TEXT NOT NULL, document_id TEXT NOT NULL,
    request_id TEXT NOT NULL UNIQUE, suggest_title INTEGER NOT NULL, completed INTEGER NOT NULL DEFAULT 0,
    PRIMARY KEY (workspace_id, index_key, document_id),
    FOREIGN KEY (workspace_id, index_key, document_id) REFERENCES index_documents(workspace_id, index_key, id)
);
