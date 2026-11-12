import type { BoundedContext, BoundedContextInput, Concept, ConceptInput, ConceptRelationship, ConceptRelationshipInput, ConceptField, ConceptFieldInput, DomainModel } from "@/modules/domain-driven-design/domain/model"

export interface DomainDrivenDesignGateway {
  readModel(signal?: AbortSignal): Promise<DomainModel>
  saveBoundedContext(input: BoundedContextInput, id?: string): Promise<BoundedContext>
  saveConcept(contextId: string, input: ConceptInput, id?: string): Promise<Concept>
  createMember(contextId: string, sourceId: string, input: ConceptInput, role: string): Promise<{ concept: Concept; relationships: ConceptRelationship[] }>
  saveRelationship(contextId: string, sourceId: string, input: ConceptRelationshipInput): Promise<ConceptRelationship>
  removeRelationship(contextId: string, sourceId: string, role: string): Promise<void>
  saveField(contextId: string, conceptId: string, input: ConceptFieldInput, id?: string): Promise<ConceptField>
  removeField(contextId: string, conceptId: string, id: string): Promise<void>
}

export function createDomainDrivenDesignGateway(call: <T>(name: string, args: Record<string, unknown>, signal?: AbortSignal) => Promise<T>, available: boolean): DomainDrivenDesignGateway {
  function invoke<T>(name: string, args: Record<string, unknown>, signal?: AbortSignal): Promise<T> {
    if (!available) return Promise.reject(new Error("Enable the DomainDrivenDesign module to use DOMAIN."))
    return call<T>(name, args, signal)
  }
  return {
    readModel: (signal) => invoke("domain_driven_design_model_get", {}, signal),
    saveBoundedContext: (input, id) => id === undefined ? invoke("domain_driven_design_context_create", { input }) : invoke("domain_driven_design_context_update", { id, input }),
    saveConcept: (contextId, input, id) => id === undefined ? invoke("domain_driven_design_concept_create", { contextId, input }) : invoke("domain_driven_design_concept_update", { contextId, id, input }),
    createMember: (contextId, sourceId, input, role) => invoke("domain_driven_design_member_create", { contextId, sourceId, input, role }),
    saveRelationship: (contextId, sourceId, input) => invoke("domain_driven_design_relationship_save", { contextId, sourceId, input }),
    async removeRelationship(contextId, sourceId, role) { await invoke("domain_driven_design_relationship_delete", { contextId, sourceId, role }) },
    saveField: (contextId, conceptId, input, id) => id === undefined ? invoke("domain_driven_design_field_create", { contextId, conceptId, input }) : invoke("domain_driven_design_field_update", { contextId, conceptId, id, input }),
    async removeField(contextId, conceptId, id) { await invoke("domain_driven_design_field_delete", { contextId, conceptId, id }) },
  }
}
