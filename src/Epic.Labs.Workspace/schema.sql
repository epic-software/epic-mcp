CREATE TABLE bounded_context (
  id TEXT PRIMARY KEY NOT NULL,
  name TEXT NOT NULL CHECK (length(trim(name)) > 0),
  purpose TEXT NOT NULL CHECK (length(trim(purpose)) > 0),
  scope TEXT NOT NULL DEFAULT '',
  exclusions TEXT NOT NULL DEFAULT '',
  notes TEXT NOT NULL DEFAULT '',
  review_status TEXT NOT NULL CHECK (review_status IN ('Draft', 'Approved'))
) STRICT;

CREATE TABLE concept (
  id TEXT PRIMARY KEY NOT NULL,
  context_id TEXT NOT NULL REFERENCES bounded_context(id) ON DELETE RESTRICT,
  name TEXT NOT NULL COLLATE NOCASE CHECK (length(trim(name)) > 0),
  definition TEXT NOT NULL CHECK (length(trim(definition)) > 0),
  kind TEXT CHECK (kind IN ('AggregateRoot', 'Entity', 'ValueObject')),
  notes TEXT NOT NULL DEFAULT '',
  review_status TEXT NOT NULL CHECK (review_status IN ('Draft', 'Approved')),
  UNIQUE (context_id, name),
  UNIQUE (context_id, id)
) STRICT;

CREATE TABLE concept_relationship (
  context_id TEXT NOT NULL,
  source_id TEXT NOT NULL,
  role TEXT NOT NULL CHECK (length(trim(role)) BETWEEN 1 AND 120),
  target_id TEXT NOT NULL,
  kind TEXT NOT NULL CHECK (kind IN ('Contains', 'References')),
  PRIMARY KEY (context_id, source_id, role),
  FOREIGN KEY (context_id, source_id) REFERENCES concept(context_id, id) ON DELETE RESTRICT,
  FOREIGN KEY (context_id, target_id) REFERENCES concept(context_id, id) ON DELETE RESTRICT,
  CHECK (kind = 'References' OR source_id <> target_id)
) STRICT;

CREATE TABLE concept_field (
  id TEXT PRIMARY KEY NOT NULL,
  context_id TEXT NOT NULL,
  concept_id TEXT NOT NULL,
  name TEXT NOT NULL COLLATE NOCASE CHECK (length(trim(name)) BETWEEN 1 AND 200),
  data_type TEXT NOT NULL CHECK (length(trim(data_type)) BETWEEN 1 AND 120),
  required INTEGER NOT NULL CHECK (required IN (0, 1)),
  notes TEXT NOT NULL DEFAULT '',
  UNIQUE (context_id, concept_id, name),
  FOREIGN KEY (context_id, concept_id) REFERENCES concept(context_id, id) ON DELETE CASCADE
) STRICT;
