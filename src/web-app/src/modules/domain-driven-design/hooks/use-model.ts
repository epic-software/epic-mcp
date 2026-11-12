import { useCallback, useEffect, useState } from "react"

import type { BoundedContextInput, ConceptInput, ConceptRelationshipInput, ConceptFieldInput, DomainModel } from "@/modules/domain-driven-design/domain/model"
import type { DomainDrivenDesignGateway } from "../gateway"

export function useModel(gateway: DomainDrivenDesignGateway, enabled: boolean) {
  const [model, setModel] = useState<DomainModel | null>(null)
  const [error, setError] = useState("")
  const [attempt, setAttempt] = useState(0)

  useEffect(() => {
    if (!enabled) { setModel(null); setError(""); return }
    const controller = new AbortController()
    setError("")
    gateway.readModel(controller.signal).then((snapshot) => { if (!controller.signal.aborted) setModel(snapshot) }).catch((reason: Error) => {
      if (!controller.signal.aborted) setError(reason.message)
    })
    return () => controller.abort()
  }, [attempt, gateway, enabled])

  const saveContext = useCallback(async (input: BoundedContextInput, id?: string) => {
    const saved = await gateway.saveBoundedContext(input, id)
    setModel((current) => current && {
      ...current,
      boundedContexts: [...current.boundedContexts.filter((context) => context.id !== saved.id), saved],
    })
    return saved
  }, [gateway])

  const saveConcept = useCallback(async (contextId: string, input: ConceptInput, id?: string) => {
    const saved = await gateway.saveConcept(contextId, input, id)
    setModel((current) => current && {
      ...current,
      concepts: [...current.concepts.filter((concept) => concept.id !== saved.id), saved],
    })
    return saved
  }, [gateway])

  const createMember = useCallback(async (contextId: string, sourceId: string, input: ConceptInput, role: string) => {
    const saved = await gateway.createMember(contextId, sourceId, input, role)
    setModel((current) => current && {
      ...current,
      concepts: [...current.concepts, saved.concept],
      relationships: [...current.relationships.filter((edge) => edge.sourceId !== sourceId), ...saved.relationships],
    })
    return saved.concept
  }, [gateway])

  const saveRelationship = useCallback(async (contextId: string, sourceId: string, input: ConceptRelationshipInput) => {
    const saved = await gateway.saveRelationship(contextId, sourceId, input)
    setModel((current) => current && { ...current, relationships: [...current.relationships.filter((edge) => !(edge.sourceId === sourceId && edge.role === saved.role)), saved] })
    return saved
  }, [gateway])

  const removeRelationship = useCallback(async (contextId: string, sourceId: string, role: string) => {
    await gateway.removeRelationship(contextId, sourceId, role)
    setModel((current) => current && { ...current, relationships: current.relationships.filter((edge) => !(edge.sourceId === sourceId && edge.role === role)) })
  }, [gateway])

  const saveField = useCallback(async (contextId: string, conceptId: string, input: ConceptFieldInput, id?: string) => {
    const saved = await gateway.saveField(contextId, conceptId, input, id)
    setModel((current) => current && { ...current, fields: [...current.fields.filter((field) => field.id !== saved.id), saved] })
    return saved
  }, [gateway])

  const removeField = useCallback(async (contextId: string, conceptId: string, id: string) => {
    await gateway.removeField(contextId, conceptId, id)
    setModel((current) => current && { ...current, fields: current.fields.filter((field) => field.id !== id) })
  }, [gateway])

  return { model, error, retry: () => setAttempt((value) => value + 1), saveContext, saveConcept, createMember, saveRelationship, removeRelationship, saveField, removeField }
}
