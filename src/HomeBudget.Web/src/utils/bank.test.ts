import { describe, expect, it } from 'vitest'
import {
  accountLogoUrl,
  bankSummary,
  fitWithin,
  formatIbanInput,
  ibanChecksumValid,
  maskedIban,
} from './bank'

describe('coordonnées bancaires', () => {
  it('vérifie la clé de l’IBAN, espaces et minuscules acceptés', () => {
    expect(ibanChecksumValid('FR76 3000 6000 0112 3456 7890 189')).toBe(true)
    expect(ibanChecksumValid('de89370400440532013000')).toBe(true)
    expect(ibanChecksumValid('FR76 3000 6000 0112 3456 7890 188')).toBe(false)
    expect(ibanChecksumValid('FR')).toBe(false)
    expect(ibanChecksumValid('76FR30006000011234567890189')).toBe(false)
  })

  it('met en forme la saisie par groupes de quatre', () => {
    expect(formatIbanInput('fr7630006000011234567890189')).toBe('FR76 3000 6000 0112 3456 7890 189')
    expect(formatIbanInput('FR76-3000 6')).toBe('FR76 3000 6')
    expect(formatIbanInput('')).toBe('')
  })

  it('masque l’IBAN et résume la banque', () => {
    expect(maskedIban('0189')).toBe('•••• 0189')
    expect(maskedIban(null)).toBeNull()
    expect(bankSummary('Banque Exemple', '0189')).toBe('Banque Exemple · •••• 0189')
    expect(bankSummary(' ', null)).toBeNull()
    expect(bankSummary(null, '0189')).toBe('•••• 0189')
  })

  it('versionne l’adresse du logo', () => {
    expect(accountLogoUrl('a1', null)).toBeNull()
    expect(accountLogoUrl('a1', '2026-11-30T10:00:00+00:00')).toBe(
      '/api/accounts/a1/logo?v=2026-11-30T10%3A00%3A00%2B00%3A00',
    )
  })

  it('réduit le logo sans le déformer ni l’agrandir', () => {
    expect(fitWithin(512, 128, 128)).toEqual({ width: 128, height: 32 })
    expect(fitWithin(100, 300, 128)).toEqual({ width: 43, height: 128 })
    expect(fitWithin(64, 32, 128)).toEqual({ width: 64, height: 32 })
  })
})
