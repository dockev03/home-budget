import { describe, expect, it } from 'vitest'
import { allocationLabel, remainingAmount, suggestedAmount } from './allocation'

const lines = (...amounts: string[]) => amounts.map((amount) => ({ amount }))

describe('remainingAmount', () => {
  it('soustrait les lignes saisies du total, au centime près', () => {
    expect(remainingAmount('100', lines('70,10', '', '9.9'))).toBe(20)
  })

  it('devient négatif quand la ventilation dépasse le total', () => {
    expect(remainingAmount('50', lines('30', '25,50'))).toBe(-5.5)
  })

  it('est inconnu sans total valide', () => {
    expect(remainingAmount('', lines('10'))).toBeNull()
    expect(remainingAmount('abc', lines('10'))).toBeNull()
  })
})

describe('suggestedAmount', () => {
  it('propose le reste positif', () => {
    expect(suggestedAmount('100', lines('66,67', ''))).toBe('33,33')
  })

  it('ne propose rien quand tout est réparti ou dépassé', () => {
    expect(suggestedAmount('100', lines('100', ''))).toBe('')
    expect(suggestedAmount('100', lines('120', ''))).toBe('')
  })
})

describe('allocationLabel', () => {
  const label = (id: string | null | undefined) => (id ? id.toUpperCase() : 'Sans catégorie')

  it('affiche la catégorie unique', () => {
    expect(allocationLabel('a', [], label)).toBe('A')
  })

  it('résume la ventilation sans doublon', () => {
    expect(
      allocationLabel(null, [{ categoryId: 'a' }, { categoryId: null }, { categoryId: 'a' }], label),
    ).toBe('Ventilée : A, Sans catégorie')
  })
})
