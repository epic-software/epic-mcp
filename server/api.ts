import type { IncomingMessage, ServerResponse } from "node:http"

import { ValidationError } from "../src/domain/model.ts"
import { describeConceptStructure } from "../src/domain/concept-structure.ts"
import { ConflictError, ModelStore, NotFoundError } from "./store.ts"

function json(response: ServerResponse, status: number, value: unknown) {
  response.writeHead(status, { "Content-Type": "application/json; charset=utf-8", "Cache-Control": "no-store" })
  response.end(JSON.stringify(value))
}

async function body(request: IncomingMessage): Promise<unknown> {
  if (!request.headers["content-type"]?.startsWith("application/json")) {
    throw new ValidationError("Content-Type must be application/json.")
  }
  const chunks: Buffer[] = []
  let size = 0
  for await (const chunk of request) {
    size += chunk.length
    if (size > 1_000_000) throw new ValidationError("Request body is too large.")
    chunks.push(chunk)
  }
  try {
    return JSON.parse(Buffer.concat(chunks).toString("utf8"))
  } catch {
    throw new ValidationError("Request body must contain valid JSON.")
  }
}

export function createApiHandler(store: ModelStore) {
  return async (request: IncomingMessage, response: ServerResponse) => {
    try {
      const path = new URL(request.url ?? "/", "http://localhost").pathname
      const method = request.method
      if (path === "/api/model" && method === "GET") {
        json(response, 200, store.readModel())
        return
      }
      if (path === "/api/bounded-contexts") {
        if (method === "GET") json(response, 200, store.readModel().boundedContexts)
        else if (method === "POST") json(response, 201, store.saveContext(await body(request), undefined, true))
        else json(response, 405, { error: "Method not allowed." })
        return
      }
      const match = /^\/api\/bounded-contexts\/([^/]+)(?:\/(concepts)(?:\/([^/]+)(?:\/(structure|members|relationships|fields)(?:\/([^/]+))?)?)?)?$/.exec(path)
      if (!match) {
        json(response, 404, { error: "API route not found." })
        return
      }
      const contextId = decodeURIComponent(match[1])
      const conceptId = match[3] && decodeURIComponent(match[3])
      if (conceptId && match[4]) {
        const root = store.getConcept(contextId, conceptId)
        const model = store.readModel()
        if (match[4] === "fields") {
          const fieldId = match[5] && decodeURIComponent(match[5])
          if (!fieldId && method === "GET") json(response, 200, model.fields.filter((field) => field.conceptId === conceptId))
          else if (!fieldId && method === "POST") json(response, 201, store.saveField(contextId, conceptId, await body(request), undefined, true))
          else if (fieldId && method === "PUT") json(response, 200, store.saveField(contextId, conceptId, await body(request), fieldId))
          else if (fieldId && method === "DELETE") { store.removeField(contextId, conceptId, fieldId); json(response, 200, { removed: true }) }
          else json(response, 405, { error: "Method not allowed." })
        } else if (match[4] === "structure" && !match[5] && method === "GET") {
          json(response, 200, { root, items: describeConceptStructure(root.id, model.concepts, model.relationships) })
        } else if (match[4] === "members" && !match[5] && method === "POST") {
          const concept = store.createMember(contextId, conceptId, await body(request))
          json(response, 201, { concept, relationships: store.readModel().relationships.filter((edge) => edge.sourceId === conceptId) })
        } else if (match[4] === "relationships" && match[5] && method === "PUT") {
          const input = await body(request)
          if (!input || typeof input !== "object" || Array.isArray(input)) throw new ValidationError("Relationship input must be an object.")
          json(response, 200, store.saveRelationship(contextId, conceptId, { ...input, role: decodeURIComponent(match[5]) }))
        } else if (match[4] === "relationships" && match[5] && method === "DELETE") {
          store.removeRelationship(contextId, conceptId, decodeURIComponent(match[5]))
          json(response, 200, { removed: true })
        } else if (match[4] === "relationships" && !match[5] && method === "GET") {
          json(response, 200, model.relationships.filter((edge) => edge.sourceId === conceptId))
        } else json(response, 405, { error: "Method not allowed." })
        return
      }
      if (!match[2]) {
        if (method === "GET") json(response, 200, { ...store.getContext(contextId), concepts: store.readModel().concepts.filter((concept) => concept.contextId === contextId) })
        else if (method === "PUT") json(response, 200, store.saveContext(await body(request), contextId))
        else json(response, 405, { error: "Method not allowed." })
      } else if (conceptId) {
        if (method === "GET") json(response, 200, store.getConcept(contextId, conceptId))
        else if (method === "PUT") json(response, 200, store.saveConcept(contextId, await body(request), conceptId))
        else json(response, 405, { error: "Method not allowed." })
      } else {
        store.getContext(contextId)
        if (method === "GET") json(response, 200, store.readModel().concepts.filter((concept) => concept.contextId === contextId))
        else if (method === "POST") json(response, 201, store.saveConcept(contextId, await body(request), undefined, true))
        else json(response, 405, { error: "Method not allowed." })
      }
    } catch (error) {
      const status = error instanceof ValidationError ? 400 : error instanceof NotFoundError ? 404 : error instanceof ConflictError ? 409 : 500
      if (status === 500) console.error(error)
      json(response, status, { error: status === 500 ? "Unable to complete the request." : (error as Error).message })
    }
  }
}
