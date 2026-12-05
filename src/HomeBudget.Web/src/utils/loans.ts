import type { Schemas } from '@/api/client'
import { formatAmount, formatDate } from './format'

export type Loan = Schemas['LoanDto']
export type LoanInstallment = Schemas['LoanInstallmentDto']
export type LoanOverview = Schemas['LoanOverviewDto']
export type LoanList = Schemas['LoanList']

/**
 * Lit un taux annuel saisi à la française : « 3,875 », « 3.5 % ». Renvoie null s'il n'est pas compris entre 0 et
 * 100 avec 4 décimales au plus.
 */
export function parseRate(text: string | number | null | undefined): number | null {
  if (typeof text === 'number') return Number.isFinite(text) && text >= 0 && text <= 100 ? text : null
  if (!text) return null
  const cleaned = text.replace(/[\s %]/g, '').replace(',', '.')
  if (!/^\d+(\.\d{1,4})?$/.test(cleaned)) return null
  const rate = Number(cleaned)
  return rate <= 100 ? rate : null
}

/** Taux au format français : « 3,875 % ». */
export function formatRate(rate: number): string {
  return `${rate.toLocaleString('fr-FR', { maximumFractionDigits: 4 })} %`
}

/** « 48 mensualités de 276,78 € (assurance comprise), jusqu'au 05/12/2029 ». */
export function loanSummary(loan: Loan): string {
  return `${loan.durationMonths} mensualités de ${formatAmount(loan.paymentWithInsurance)}${
    loan.monthlyInsurance > 0 ? ' (assurance comprise)' : ''
  }, jusqu'au ${formatDate(loan.endDate)}`
}

/** Part du capital déjà remboursée, de 0 à 100. */
export function repaidPercent(loan: Pick<Loan, 'principal' | 'remainingPrincipal'>): number {
  if (loan.principal <= 0) return 0
  return Math.round(((loan.principal - loan.remainingPrincipal) / loan.principal) * 100)
}

/** Durée lisible : « 4 ans », « 2 ans et 3 mois », « 9 mois ». */
export function durationLabel(months: number): string {
  const years = Math.floor(months / 12)
  const rest = months % 12
  const y = years === 0 ? '' : years === 1 ? '1 an' : `${years} ans`
  const m = rest === 0 ? '' : `${rest} mois`
  return y && m ? `${y} et ${m}` : y || m
}

/** Mensualités qui restent à payer. */
export function remainingInstallments(loan: Pick<Loan, 'durationMonths' | 'paidCount'>): number {
  return Math.max(0, loan.durationMonths - loan.paidCount)
}

/** « Organisme · Objet · réf. 123 », ou une chaîne vide si rien n'est saisi (A13). */
export function contractLine(loan: Partial<Pick<Loan, 'lender' | 'purpose' | 'reference'>>): string {
  return [loan.lender, loan.purpose, loan.reference ? `réf. ${loan.reference}` : null]
    .filter(Boolean)
    .join(' · ')
}

/** État de la récurrence des mensualités (A13) : absente, à vérifier ou à jour. */
export function recurrenceStatus(loan: Pick<Loan, 'recurrenceId' | 'recurrenceIssues'>): {
  text: string
  color: string
} {
  if (!loan.recurrenceId) return { text: 'Sans récurrence', color: 'grey' }
  if (loan.recurrenceIssues.length) return { text: 'Récurrence à vérifier', color: 'warning' }
  return { text: 'Récurrence à jour', color: 'success' }
}

export interface LoanYear {
  year: number
  count: number
  payment: number
  interest: number
  insurance: number
  principal: number
}

const cents = (value: number) => Math.round(value * 100) / 100

/** Totaux du tableau d'amortissement par année civile : mensualités (assurance comprise), intérêts, assurance, capital. */
export function yearTotals(schedule: LoanInstallment[]): LoanYear[] {
  const years = new Map<number, LoanYear>()
  for (const i of schedule) {
    const year = Number(i.date.slice(0, 4))
    const total = years.get(year) ?? { year, count: 0, payment: 0, interest: 0, insurance: 0, principal: 0 }
    total.count++
    total.payment = cents(total.payment + i.payment + i.insurance)
    total.interest = cents(total.interest + i.interest)
    total.insurance = cents(total.insurance + i.insurance)
    total.principal = cents(total.principal + i.principal)
    years.set(year, total)
  }
  return [...years.values()]
}
