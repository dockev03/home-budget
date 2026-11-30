/**
 * Mois budgétaire d'une opération (R9) : mois du budget où elle compte, s'il diffère de celui de sa date.
 * Le solde des comptes suit toujours la date.
 */

const shortMonths = [
  'janv.',
  'févr.',
  'mars',
  'avr.',
  'mai',
  'juin',
  'juil.',
  'août',
  'sept.',
  'oct.',
  'nov.',
  'déc.',
]

/** Mois qui suit celui d'une date « AAAA-MM-JJ », au format « AAAA-MM » ; vide si la date est vide. */
export function nextMonth(date: string): string {
  const [year, month] = date.split('-').map(Number)
  if (!year || !month) return ''
  const next = month === 12 ? { y: year + 1, m: 1 } : { y: year, m: month + 1 }
  return `${next.y}-${String(next.m).padStart(2, '0')}`
}

/** Repère d'une opération comptée dans un autre mois : « → déc. », avec l'année si elle diffère de celle de la date. */
export function budgetMonthBadge(date: string, referenceMonth: string | null | undefined): string | null {
  if (!referenceMonth) return null
  const [year, month] = referenceMonth.split('-').map(Number)
  if (!year || !month) return null
  const label = shortMonths[month - 1]
  return year === Number(date.slice(0, 4)) ? `→ ${label}` : `→ ${label} ${year}`
}

/** Mois budgétaire en toutes lettres : « décembre 2026 ». */
export function budgetMonthTitle(referenceMonth: string | null | undefined): string {
  if (!referenceMonth) return ''
  const [year, month] = referenceMonth.split('-').map(Number)
  return new Date(year!, month! - 1, 1).toLocaleDateString('fr-FR', { month: 'long', year: 'numeric' })
}

/** Choix du mois budgétaire d'une récurrence, en périodes après celle de l'échéance. */
export const budgetMonthOffsets = [
  { value: 0, title: 'Mois de l’échéance' },
  { value: 1, title: 'Mois suivant' },
  { value: -1, title: 'Mois précédent' },
] as const
