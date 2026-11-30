import { describe, expect, it } from 'vitest'
import { budgetMonthBadge, budgetMonthTitle, nextMonth } from './budgetMonth'

describe('mois budgétaire', () => {
  it('donne le mois suivant, en passant l’année', () => {
    expect(nextMonth('2026-11-28')).toBe('2026-12')
    expect(nextMonth('2026-12-28')).toBe('2027-01')
    expect(nextMonth('')).toBe('')
  })

  it('affiche un repère court, avec l’année seulement si elle change', () => {
    expect(budgetMonthBadge('2026-11-28', '2026-12-01')).toBe('→ déc.')
    expect(budgetMonthBadge('2026-12-28', '2027-01-01')).toBe('→ janv. 2027')
    expect(budgetMonthBadge('2026-11-28', null)).toBeNull()
    expect(budgetMonthTitle('2026-12-01')).toBe('décembre 2026')
  })
})
