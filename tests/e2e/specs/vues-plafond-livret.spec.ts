import { expect, test, type Page } from '@playwright/test'
import { login, watchCsp } from './helpers'

const menu = (page: Page, title: string) =>
  page.locator('.v-navigation-drawer').getByText(title, { exact: true }).click()

async function pick(page: Page, label: string, option: string) {
  await page
    .getByRole('dialog')
    .getByRole('combobox', { name: label })
    .first()
    .locator('xpath=ancestor::div[contains(@class, "v-field ")][1]')
    .click()
  await page.getByRole('listbox', { name: label }).getByRole('option', { name: option, exact: true }).click()
}

// Après « vues-credits-rapports » (ordre alphabétique). Le nom « LDDS » n'est utilisé par aucune autre spec.
test('livret : solde minimum, plafond et jauge de la place restante (A12)', async ({ page }, testInfo) => {
  test.skip(testInfo.project.name !== 'desktop', 'Les données sont créées une seule fois.')
  const csp = watchCsp(page)
  await login(page)
  await menu(page, 'Comptes')
  await page.getByRole('button', { name: 'Nouveau compte' }).click()
  const dialog = page.getByRole('dialog')
  await dialog.getByLabel('Nom').fill('LDDS')
  // Minimum et plafond n'apparaissent que pour un compte d'épargne.
  await expect(dialog.getByLabel('Plafond (hors intérêts)')).toHaveCount(0)
  await pick(page, 'Type', 'Épargne')
  await dialog.getByLabel('Solde initial').fill('11 000')
  await dialog.getByLabel('Solde minimum').fill('15')
  await dialog.getByLabel('Plafond (hors intérêts)').fill('10')
  await expect(dialog.getByText('Le plafond est inférieur au solde minimum.')).toBeVisible()
  await dialog.getByLabel('Plafond (hors intérêts)').fill('12 000')
  await dialog.getByRole('button', { name: 'Enregistrer' }).click()

  const row = page.locator('.v-list-item').filter({ hasText: 'LDDS' })
  const gauge = row.getByTestId('ceiling-gauge')
  await expect(gauge).toContainText('1 000,00 € disponibles avant le plafond de 12 000,00 €')
  await expect(gauge.locator('.v-progress-linear')).toHaveAttribute('aria-valuenow', /^91/)
  await expect(row.getByTestId('below-minimum')).toHaveCount(0)
  expect(csp).toEqual([])
})
