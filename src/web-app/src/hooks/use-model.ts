import { useCallback, useEffect, useState } from "react"

import type { BoundedContextInput, ConceptInput, ConceptRelationshipInput, ConceptFieldInput, DomainModel } from "@/domain/model"
import * as api from "@/lib/model-api"

export function useModel() {
  const [model, setModel] = useState<DomainModel | null>(null)
  const [error, setError] = useState("")
  const [attempt, setAttempt] = useState(0)

  useEffect(() => {
    const controller = new AbortController()
    setError("")
    api.readModel(controller.signal).then(setModel).catch((reason: Error) => {
      if (!controller.signal.aborted) setError(reason.message)
    })
    return () => controller.abort()
  }, [attempt])

  const saveContext = useCallback(async (input: BoundedContextInput, id?: string) => {
    const saved = await api.saveBoundedContext(input, id)
    setModel((current) => current && {
      ...current,
      boundedContexts: [...current.boundedContexts.filter((context) => context.id !== saved.id), saved],
    })
    return saved
  }, [])

  const saveConcept = useCallback(async (contextId: string, input: ConceptInput, id?: string) => {
    const saved = await api.saveConcept(contextId, input, id)
    setModel((current) => current && {
      ...current,
      concepts: [...current.concepts.filter((concept) => concept.id !== saved.id), saved],
    })
    return saved
  }, [])

  const createMember = useCallback(async (contextId: string, sourceId: string, input: ConceptInput, role: string) => {
    const saved = await api.createMember(contextId, sourceId, input, role)
    setModel((current) => current && {
      ...current,
      concepts: [...current.concepts, saved.concept],
      relationships: [...current.relationships.filter((edge) => edge.sourceId !== sourceId), ...saved.relationships],
    })
    return saved.concept
  }, [])

  const saveRelationship = useCallback(async (contextId: string, sourceId: string, input: ConceptRelationshipInput) => {
    const saved = await api.saveRelationship(contextId, sourceId, input)
    setModel((current) => current && { ...current, relationships: [...current.relationships.filter((edge) => !(edge.sourceId === sourceId && edge.role === saved.role)), saved] })
    return saved
  }, [])

  const removeRelationship = useCallback(async (contextId: string, sourceId: string, role: string) => {
    await api.removeRelationship(contextId, sourceId, role)
    setModel((current) => current && { ...current, relationships: current.relationships.filter((edge) => !(edge.sourceId === sourceId && edge.role === role)) })
  }, [])

  const saveField = useCallback(async (contextId: string, conceptId: string, input: ConceptFieldInput, id?: string) => {
    const saved = await api.saveField(contextId, conceptId, input, id)
    setModel((current) => current && { ...current, fields: [...current.fields.filter((field) => field.id !== saved.id), saved] })
    return saved
  }, [])

  const removeField = useCallback(async (contextId: string, conceptId: string, id: string) => {
    await api.removeField(contextId, conceptId, id)
    setModel((current) => current && { ...current, fields: current.fields.filter((field) => field.id !== id) })
  }, [])

  return { model, error, retry: () => setAttempt((value) => value + 1), saveContext, saveConcept, createMember, saveRelationship, removeRelationship, saveField, removeField }
}
