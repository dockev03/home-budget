import { expect, test, type Page } from '@playwright/test'
import { login, watchCsp } from './helpers'

/** Choisit une valeur dans un v-select / v-autocomplete du dialogue ouvert, à partir de son libellé. */
async function pick(page: Page, label: string, option: string) {
  await page
    .getByRole('dialog')
    .getByRole('combobox', { name: label })
    .first()
    .locator('xpath=ancestor::div[contains(@class, "v-field ")][1]')
    .click()
  await page.getByRole('listbox', { name: label }).getByRole('option', { name: option, exact: true }).click()
}

const iso = (d: Date) =>
  `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`

// Après « operations » (compte « Compte joint »). Le tiers « Novatek » n'est utilisé par aucune autre spec.
test('salaire compté dans le mois suivant (B16, R9)', async ({ page }, testInfo) => {
  test.skip(testInfo.project.name !== 'desktop', 'Les données sont créées une seule fois.')
  const csp = watchCsp(page)
  await login(page)
  await page.locator('.v-navigation-drawer').getByText('Opérations', { exact: true }).click()
  await page.getByRole('button', { name: 'Nouvelle opération' }).click()

  const dialog = page.getByRole('dialog')
  await dialog.getByRole('button', { name: 'Revenu' }).click()
  await pick(page, 'Compte', 'Compte joint')
  await dialog.getByRole('combobox', { name: 'Tiers' }).fill('Novatek')
  await dialog.getByLabel('Montant', { exact: true }).fill('2 500')
  const today = new Date()
  await dialog.getByLabel('Date', { exact: true }).fill(iso(today))

  // Le champ n'apparaît qu'avec le raccourci, prérempli avec le mois suivant.
  await expect(dialog.getByTestId('reference-month')).toHaveCount(0)
  await dialog.getByTestId('count-next-month').click()
  const next = new Date(today.getFullYear(), today.getMonth() + 1, 1)
  await expect(dialog.getByRole('textbox', { name: 'Mois budgétaire' })).toHaveValue(iso(next).slice(0, 7))
  await dialog.getByRole('button', { name: 'Enregistrer' }).click()

  const row = page.locator('.v-list-item', { hasText: 'Novatek' })
  await expect(row.getByTestId('budget-month')).toContainText('→')
  await expect(row).toContainText('2 500,00')

  // À la réouverture, le mois budgétaire est conservé.
  await row.click()
  await expect(page.getByRole('dialog').getByRole('textbox', { name: 'Mois budgétaire' })).toHaveValue(
    iso(next).slice(0, 7),
  )
  expect(csp).toEqual([])
})
