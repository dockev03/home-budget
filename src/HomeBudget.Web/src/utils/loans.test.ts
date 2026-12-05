import { describe, expect, it } from 'vitest'
import {
  contractLine,
  durationLabel,
  formatRate,
  loanSummary,
  parseRate,
  recurrenceStatus,
  remainingInstallments,
  repaidPercent,
  yearTotals,
  type Loan,
  type LoanInstallment,
} from './loans'

const loan = {
  principal: 12000,
  remainingPrincipal: 9000,
  durationMonths: 48,
  paymentWithInsurance: 276.78,
  monthlyInsurance: 6.5,
  endDate: '2029-12-05',
} as Loan

describe('parseRate', () => {
  it('lit un taux à la française, 4 décimales au plus', () => {
    expect(parseRate('3,875')).toBe(3.875)
    expect(parseRate(' 3.5 % ')).toBe(3.5)
    expect(parseRate('0')).toBe(0)
    expect(parseRate(2)).toBe(2)
  })

  it('refuse un taux négatif, supérieur à 100 % ou trop précis', () => {
    expect(parseRate('-1')).toBeNull()
    expect(parseRate('101')).toBeNull()
    expect(parseRate('3,12345')).toBeNull()
    expect(parseRate('')).toBeNull()
    expect(parseRate('abc')).toBeNull()
  })
})

describe('affichage du crédit', () => {
  it('formate le taux, la synthèse et la durée', () => {
    expect(formatRate(3.875)).toBe('3,875 %')
    expect(loanSummary(loan)).toMatch(
      /^48 mensualités de 276,78\s€ \(assurance comprise\), jusqu'au 05\/12\/2029$/,
    )
    expect(loanSummary({ ...loan, monthlyInsurance: 0 })).not.toContain('assurance')
    expect(durationLabel(48)).toBe('4 ans')
    expect(durationLabel(27)).toBe('2 ans et 3 mois')
    expect(durationLabel(9)).toBe('9 mois')
    expect(durationLabel(12)).toBe('1 an')
  })

  it('calcule la part du capital remboursée', () => {
    expect(repaidPercent(loan)).toBe(25)
    expect(repaidPercent({ ...loan, principal: 0 })).toBe(0)
  })
})

describe('suivi du prêt (A13)', () => {
  it('compte les mensualités restantes', () => {
    expect(remainingInstallments({ durationMonths: 24, paidCount: 3 })).toBe(21)
    expect(remainingInstallments({ durationMonths: 24, paidCount: 24 })).toBe(0)
  })

  it('résume le contrat sans les champs vides', () => {
    expect(contractLine({ lender: 'Organisme', purpose: 'Achat', reference: '42' })).toBe(
      'Organisme · Achat · réf. 42',
    )
    expect(contractLine({ lender: 'Organisme', purpose: null, reference: null })).toBe('Organisme')
    expect(contractLine({})).toBe('')
  })

  it('donne l’état de la récurrence des mensualités', () => {
    expect(recurrenceStatus({ recurrenceId: null, recurrenceIssues: [] }).color).toBe('grey')
    expect(recurrenceStatus({ recurrenceId: 'r', recurrenceIssues: ['écart'] }).color).toBe('warning')
    expect(recurrenceStatus({ recurrenceId: 'r', recurrenceIssues: [] }).color).toBe('success')
  })

  it('totalise le tableau par année civile, au centime', () => {
    const row = (number: number, date: string, principal: number): LoanInstallment => ({
      number,
      date,
      payment: principal + 0.1,
      interest: 0.1,
      principal,
      insurance: 0.2,
      remaining: 0,
    })
    const years = yearTotals([
      row(1, '2026-11-07', 60.58),
      row(2, '2026-12-07', 60.58),
      row(3, '2027-01-07', 60.66),
    ])
    expect(years).toEqual([
      { year: 2026, count: 2, payment: 121.76, interest: 0.2, insurance: 0.4, principal: 121.16 },
      { year: 2027, count: 1, payment: 60.96, interest: 0.1, insurance: 0.2, principal: 60.66 },
    ])
  })
})
