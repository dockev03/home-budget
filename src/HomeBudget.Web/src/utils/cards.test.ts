import { describe, expect, it } from 'vitest'
import type { Schemas } from '@/api/client'
import { availableText, cardDays, dayTitle, nextDebitText } from './cards'

const nbsp = (s: string) => s.replace(/[  ]/g, ' ')

const account = (patch: Partial<Schemas['AccountDto']>) =>
  ({
    type: 'DeferredCard',
    nextDebitDate: '2026-04-05',
    nextDebitAmount: 70,
    availableBalance: null,
    deferredCardBalance: null,
    ...patch,
  }) as Schemas['AccountDto']

describe('cartes à débit différé', () => {
  it('propose les jours 1 à 31, le 31 valant fin de mois', () => {
    expect(cardDays).toHaveLength(31)
    expect(dayTitle(5)).toBe('Le 5')
    expect(cardDays[30]).toEqual({ value: 31, title: 'Fin de mois' })
  })

  it('résume le prochain débit', () => {
    expect(nbsp(nextDebitText(account({}), 'Compte joint')!)).toBe(
      'Débit de 70,00 € le 05/04/2026 sur Compte joint',
    )
    expect(nbsp(nextDebitText(account({ nextDebitAmount: -12.5 }))!)).toBe('Crédit de 12,50 € le 05/04/2026')
    expect(nextDebitText(account({ nextDebitAmount: 0 }))).toBe('Rien à débiter le 05/04/2026')
    expect(nextDebitText(account({ type: 'Checking' }))).toBeNull()
  })

  it('donne le solde disponible du compte courant', () => {
    expect(availableText(account({ type: 'Checking' }))).toBeNull()
    expect(
      nbsp(availableText(account({ type: 'Checking', availableBalance: 1840, deferredCardBalance: -30 }))!),
    ).toBe('Disponible 1 840,00 € · encours carte -30,00 €')
  })
})
