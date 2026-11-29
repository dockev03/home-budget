import type { Schemas } from '@/api/client'

export type AccountType = Schemas['AccountType']
export type CategoryKind = Schemas['CategoryKind']

export const accountTypes: { value: AccountType; title: string; icon: string }[] = [
  { value: 'Checking', title: 'Compte courant', icon: 'wallet' },
  { value: 'Savings', title: 'Épargne', icon: 'piggy-bank' },
  { value: 'Investment', title: 'Investissement', icon: 'chart-line' },
  { value: 'Cash', title: 'Espèces', icon: 'cash' },
  { value: 'Credit', title: 'Crédit', icon: 'credit-card' },
  { value: 'DeferredCard', title: 'Carte à débit différé', icon: 'credit-card' },
]

export const categoryKinds: { value: CategoryKind; title: string }[] = [
  { value: 'Income', title: 'Revenus' },
  { value: 'Fixed', title: 'Dépenses fixes' },
  { value: 'Variable', title: 'Dépenses variables' },
  { value: 'Savings', title: 'Épargne' },
]

export const accountTypeTitle = (type: AccountType) =>
  accountTypes.find((t) => t.value === type)?.title ?? type
export const categoryKindTitle = (kind: CategoryKind) =>
  categoryKinds.find((k) => k.value === kind)?.title ?? kind

export type PaymentMethod = Schemas['PaymentMethod']

/** Modes de paiement (B14), dans l'ordre de la liste de choix. */
export const paymentMethods: { value: PaymentMethod; title: string }[] = [
  { value: 'Card', title: 'Carte bancaire' },
  { value: 'Check', title: 'Chèque' },
  { value: 'DirectDebit', title: 'Prélèvement' },
  { value: 'Transfer', title: 'Virement' },
  { value: 'Cash', title: 'Espèces' },
  { value: 'PayPal', title: 'PayPal' },
  { value: 'Wero', title: 'Wero' },
  { value: 'Other', title: 'Autre' },
]

export const paymentMethodTitle = (method: PaymentMethod | null | undefined) =>
  method ? (paymentMethods.find((m) => m.value === method)?.title ?? method) : null

/** « Chèque n° 1234567 », « Carte bancaire » ; null sans mode. */
export const paymentText = (method: PaymentMethod | null | undefined, checkNumber?: string | null) =>
  method === 'Check' && checkNumber ? `Chèque n° ${checkNumber}` : paymentMethodTitle(method)
