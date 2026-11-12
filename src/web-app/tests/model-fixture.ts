import { readFileSync } from "node:fs"

import type { DomainModel } from "../src/modules/domain-driven-design/domain/model.ts"

export function modelFixture(): DomainModel {
  const read = (name: string) => JSON.parse(readFileSync(new URL(`../../Epic.DomainDrivenDesign.Domain/${name}.json`, import.meta.url), "utf8")) as DomainModel
  const seed = read("seed")
  const definitions = read("finding-model")
  const concepts = new Map([...seed.concepts, ...definitions.concepts].map((concept) => [concept.id, concept]))
  return {
    boundedContexts: seed.boundedContexts,
    concepts: [...concepts.values()].sort((a, b) => a.name.localeCompare(b.name)),
    relationships: definitions.relationships,
    fields: [],
  }
}
