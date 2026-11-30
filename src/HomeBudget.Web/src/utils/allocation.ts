import { parseAmount, roundCents } from './format'

/** Ligne de ventilation saisie (B5, E11), montant dans le sens de l'opération. */
export interface AllocationLine {
  categoryId: string | null
  amount: string
  memo: string
  tags: string[]
  /** Dépense que cette ligne rembourse (B11), pour une opération seulement ; absent = aucune. */
  reimbursesId?: string | null
}

export const emptyAllocationLine = (): AllocationLine => ({
  categoryId: null,
  amount: '',
  memo: '',
  tags: [],
})

/** Montant en saisie : « 12,5 ». */
export const amountInput = (value: number) => String(roundCents(value)).replace('.', ',')

/** Reste à répartir : total moins la somme des lignes ; null si le total n'est pas un montant valide. */
export function remainingAmount(total: string, lines: Pick<AllocationLine, 'amount'>[]): number | null {
  const value = parseAmount(total)
  if (value === null) return null
  return roundCents(lines.reduce((rest, l) => rest - (parseAmount(l.amount) ?? 0), value))
}

/** Montant proposé pour une ligne vide : le reste à répartir, s'il est positif. */
export function suggestedAmount(total: string, lines: Pick<AllocationLine, 'amount'>[]): string {
  const rest = remainingAmount(total, lines)
  return rest !== null && rest > 0 ? amountInput(rest) : ''
}

/** Catégorie affichée d'une récurrence : la sienne, ou « Ventilée : A, B » (E11). */
export function allocationLabel(
  categoryId: string | null | undefined,
  lines: { categoryId?: string | null }[],
  categoryLabel: (id: string | null | undefined) => string,
): string {
  if (lines.length === 0) return categoryLabel(categoryId)
  return `Ventilée : ${[...new Set(lines.map((l) => categoryLabel(l.categoryId)))].join(', ')}`
}
