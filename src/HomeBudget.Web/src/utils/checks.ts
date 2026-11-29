import type { Schemas } from '@/api/client'
import { formatDate } from './format'

export type PendingCheck = Schemas['PendingCheckDto']
export type CheckGap = Schemas['CheckGapDto']

/** Ancienneté d'un chèque non encaissé (B15) : « émis il y a 12 jours », ou sa péremption. */
export function checkAgeText(check: PendingCheck): string {
  if (check.isExpired) return `périmé depuis le ${formatDate(check.expiresOn)}`
  const issued = check.amount < 0 ? 'émis' : 'reçu'
  if (check.ageDays === 0) return `${issued} aujourd’hui`
  return `${issued} il y a ${check.ageDays} jour${check.ageDays > 1 ? 's' : ''}`
}

/** Couleur de l'ancienneté : alerte au-delà du délai choisi pour les notifications, erreur une fois périmé. */
export function checkAgeColor(check: PendingCheck, alertDays: number): string | undefined {
  if (check.isExpired) return 'error'
  return alertDays > 0 && check.ageDays >= alertDays ? 'warning' : undefined
}

/** « n° 0001231 et 0001232 », « n° 0001231 à 0001235 » au-delà de deux. */
export function gapText(gap: CheckGap): string {
  const missing = gap.missing
  if (missing.length === 1) return `n° ${missing[0]}`
  if (missing.length === 2) return `n° ${missing[0]} et ${missing[1]}`
  return `n° ${missing[0]} à ${missing[missing.length - 1]}`
}
