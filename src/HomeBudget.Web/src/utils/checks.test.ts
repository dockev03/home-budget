import { describe, expect, it } from 'vitest'
import { checkAgeColor, checkAgeText, gapText, type PendingCheck } from './checks'

const check = (ageDays: number, amount = -45, isExpired = false): PendingCheck => ({
  transactionId: 't',
  accountId: 'a',
  date: '2026-11-01',
  checkNumber: '0001234',
  payeeName: null,
  label: null,
  amount,
  ageDays,
  expiresOn: '2027-11-09',
  isExpired,
  version: 1,
})

describe('checkAgeText', () => {
  it('dit depuis quand un chèque est émis ou reçu', () => {
    expect(checkAgeText(check(0))).toBe('émis aujourd’hui')
    expect(checkAgeText(check(1))).toBe('émis il y a 1 jour')
    expect(checkAgeText(check(12, 80))).toBe('reçu il y a 12 jours')
  })

  it('signale un chèque périmé', () => {
    expect(checkAgeText(check(400, -45, true))).toBe('périmé depuis le 09/11/2027')
  })
})

describe('checkAgeColor', () => {
  it('alerte au-delà du délai, erreur une fois périmé', () => {
    expect(checkAgeColor(check(10), 30)).toBeUndefined()
    expect(checkAgeColor(check(30), 30)).toBe('warning')
    expect(checkAgeColor(check(30), 0)).toBeUndefined()
    expect(checkAgeColor(check(400, -45, true), 30)).toBe('error')
  })
})

describe('gapText', () => {
  it('liste les numéros manquants', () => {
    expect(gapText({ accountId: 'a', after: '1', before: '3', missing: ['2'] })).toBe('n° 2')
    expect(gapText({ accountId: 'a', after: '1', before: '4', missing: ['2', '3'] })).toBe('n° 2 et 3')
    expect(gapText({ accountId: 'a', after: '1', before: '6', missing: ['2', '3', '4', '5'] })).toBe(
      'n° 2 à 5',
    )
  })
})
