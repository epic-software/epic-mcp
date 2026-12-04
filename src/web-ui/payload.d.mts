/** Checks one value. The path names the value inside the whole result and is empty for the result itself. */
export type Parser<T> = (value: unknown, path: string) => T

export class PayloadMismatch extends Error {}

export const text: Parser<string>
export const number: Parser<number>
export const flag: Parser<boolean>

export function oneOf<const T extends string | number | boolean>(...allowed: T[]): Parser<T>

export function nullable<T>(parser: Parser<T>): Parser<T | null>

/** A member the server may leave out. */
export function optional<T>(parser: Parser<T>): Parser<T | undefined>

export function list<T>(parser: Parser<T>): Parser<T[]>

export function dictionary<T>(parser: Parser<T>): Parser<Record<string, T>>

/**
 * An object with every member of T. Members the server adds beyond T are kept and ignored.
 * Every member of T needs its own parser, so this declaration is the one place that states the type of server data.
 */
export function shape<T extends object>(members: { [K in keyof T]-?: Parser<T[K]> }): Parser<T>

/** Parses one tool result. A mismatch becomes an ordinary error that names the tool and the member. */
export function parseToolResult<T>(tool: string, parse: Parser<T>, value: unknown): T
