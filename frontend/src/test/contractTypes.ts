// Compile-time checks that a sample of real API JSON (contracts/*.json) fits a type in src/api/types.ts.
// JSON imports widen string unions to string, so enum values are checked at run time instead (contracts.test.tsx).

/** The type as it arrives in an imported JSON file: string unions become string, everything else stays. */
export type Json<T> = T extends string
  ? string
  : T extends number
    ? number
    : T extends boolean
      ? boolean
      : T extends null | undefined
        ? T
        : T extends readonly (infer Item)[]
          ? Json<Item>[]
          : T extends object
            ? { [Key in keyof T]: Json<T[Key]> }
            : T

/** Paths of fields the sample has but the frontend type doesn't, e.g. "$.items[].lastActivityAt". */
export type ExtraFields<Sample, Type, Path extends string = '$'> = Sample extends readonly (infer SampleItem)[]
  ? NonNullable<Type> extends readonly (infer TypeItem)[]
    ? ExtraFields<SampleItem, TypeItem, `${Path}[]`>
    : never
  : Sample extends object
    ? NonNullable<Type> extends readonly unknown[]
      ? never
      : NonNullable<Type> extends object
        ? {
            [Key in keyof Sample & string]: Key extends keyof NonNullable<Type>
              ? ExtraFields<Sample[Key], NonNullable<Type>[Key], `${Path}.${Key}`>
              : `${Path}.${Key}`
          }[keyof Sample & string]
        : never
    : never

type NoExtraFields<Sample, Type> = [ExtraFields<Sample, Type>] extends [never]
  ? unknown
  : { 'API fields missing from the frontend type': ExtraFields<Sample, Type> }

/**
 * Checks, when TypeScript compiles, that `sample` has every field `Type` requires with the right kinds of value
 * and no fields `Type` doesn't know about, then returns it as a `Type`:
 *
 *   const ticket = contract<TicketDetail>()(ticketSample)
 */
export function contract<Type>() {
  return <Sample extends Json<Type>>(sample: Sample & NoExtraFields<Sample, Type>): Type => sample as unknown as Type
}
