# Knowledge Index requirements

- A Knowledge Index belongs to a workspace and is addressed by workspace ID and a stable short key. The key uses 1 through 20 lowercase ASCII letters, digits, or hyphens and must be safe as a Windows directory name. Storage must enforce key uniqueness per workspace.
- The index creates dossiers and tracks their IDs. Dossiers remain separate aggregates so editing a recording or statement does not require changing the index.
- A dossier counts distinct recording IDs within its scope. Recording and statement edits preserve their original identity and creation time. Statement revisions preserve their wording and ordered source evidence, including exact passages.
- A recording revision can place multiple statement revisions, including the same revision used by another recording. An embed pins a revision within the same dossier. Its offset is an ordered UTF-16 insertion position within the recording Markdown. Equal offsets keep their supplied order. An offset cannot split a surrogate pair or CRLF line ending.
- An index owns one level of folders. Folder names are stable, are safe as Windows directory names, and are unique within the index ignoring case.
- Each document belongs to a folder in the same index. Its original filename is a safe leaf name ending in .md, ignoring case. The folder rejects duplicate original names ignoring case. Different folders may use the same original name.
- The document ID is an eight-character lowercase Crockford Base32 key, unique within its index. The original filename remains available for display and download.
- Document metadata preserves the title, description, and measured byte count. A missing title defaults to the original filename stem. A missing description defaults to empty. The size is between zero and 10 MiB inclusive.
- The upload service validates UTF-8 and the byte limit. Storage commits the exact bytes, digest, and metadata together and retries generated ID collisions. The reader verifies byte count and digest.
