import type { Schemas } from '@/api/client'
import { formatAmount, formatDate } from './format'

/** Cartes à débit différé (A10) : jours d'arrêté et de débit, résumés des soldes. */

type Account = Schemas['AccountDto']
export type CardStatementList = Schemas['CardStatementList']
export type CardStatement = Schemas['CardStatementDto']

/** Dernier jour proposé : il vaut « fin de mois » pour un mois plus court. */
export const LAST_DAY = 31

/** Jours 1 à 31 pour un sélecteur ; le 31 est la fin de mois. */
export const cardDays = Array.from({ length: LAST_DAY }, (_, i) => ({ value: i + 1, title: dayTitle(i + 1) }))

export function dayTitle(day: number): string {
  return day === LAST_DAY ? 'Fin de mois' : `Le ${day}`
}

/** Prochain débit d'une carte, en une phrase ; null pour un autre compte. */
export function nextDebitText(account: Account, debitAccountName?: string): string | null {
  if (account.type !== 'DeferredCard' || account.nextDebitDate == null || account.nextDebitAmount == null)
    return null
  const target = debitAccountName ? ` sur ${debitAccountName}` : ''
  if (account.nextDebitAmount === 0) return `Rien à débiter le ${formatDate(account.nextDebitDate)}${target}`
  const verb = account.nextDebitAmount > 0 ? 'Débit' : 'Crédit'
  return `${verb} de ${formatAmount(Math.abs(account.nextDebitAmount))} le ${formatDate(account.nextDebitDate)}${target}`
}

/** Solde disponible d'un compte courant à carte différée ; null sans carte rattachée. */
export function availableText(account: Account): string | null {
  if (account.availableBalance == null || account.deferredCardBalance == null) return null
  return `Disponible ${formatAmount(account.availableBalance)} · encours carte ${formatAmount(account.deferredCardBalance)}`
}
