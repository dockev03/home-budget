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

async function createAccount(page: Page, name: string, balance: string, type?: string) {
  await page.getByRole('button', { name: 'Nouveau compte' }).click()
  await page.getByRole('dialog').getByLabel('Nom').fill(name)
  if (type) await pick(page, 'Type', type)
  await page.getByRole('dialog').getByLabel('Solde initial').fill(balance)
  await page.getByRole('dialog').getByRole('button', { name: 'Enregistrer' }).click()
  await expect(page.getByRole('dialog')).toBeHidden()
}

/** Date ISO du jour, décalée de quelques mois. */
function isoMonthsAgo(months: number): string {
  const d = new Date()
  d.setDate(1)
  d.setMonth(d.getMonth() - months)
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-07`
}

// Après « vues-credits-rapports » (ordre alphabétique). Les noms « Banque moto » et « Crédit moto » ne servent nulle part ailleurs.
test('prêts : contrat, compte de prélèvement, récurrence des mensualités et jauge (A13)', async ({
  page,
}, testInfo) => {
  test.skip(testInfo.project.name !== 'desktop', 'Les données sont créées une seule fois.')
  const csp = watchCsp(page)
  await login(page)
  await menu(page, 'Comptes')
  await createAccount(page, 'Banque moto', '2 000')
  await createAccount(page, 'Crédit moto', '-1 454', 'Crédit')

  // Crédit gratuit de 1 454 € en 24 mensualités, commencé il y a quelques mois.
  await page.getByRole('button', { name: 'Crédit Crédit moto' }).click()
  const loan = page.getByTestId('loan')
  await loan.getByLabel('Capital emprunté').fill('1 454')
  await loan.getByLabel('Taux annuel').fill('0')
  await loan.getByLabel('Durée').fill('24')
  await loan.getByLabel('Première mensualité').fill(isoMonthsAgo(2))
  await loan.getByLabel('TAEG (facultatif)').fill('0')
  await loan.getByLabel('Prêteur').fill('Organisme moto')
  await loan.getByLabel('Objet du crédit').fill('Équipement moto')
  await pick(page, 'Compte de prélèvement', 'Banque moto')
  await loan.getByRole('button', { name: 'Enregistrer' }).click()
  await expect(loan.getByTestId('loan-payment')).toContainText('60,58')
  await expect(loan.getByTestId('loan-contract')).toContainText('Organisme moto · Équipement moto')
  await expect(loan.getByTestId('loan-next')).toContainText('prélevé sur Banque moto')

  // La récurrence reprend les mensualités restantes.
  await loan.getByTestId('loan-create-recurrence').click()
  await expect(loan.getByTestId('loan-recurrence')).toContainText('« Mensualité Crédit moto »')
  await expect(loan.getByTestId('loan-recurrence').locator('.v-alert')).toHaveCount(0)
  await loan.getByRole('button', { name: 'Par année' }).click()
  await expect(loan.getByTestId('loan-years').locator('tbody tr')).not.toHaveCount(0)
  await loan.getByRole('button', { name: 'Fermer' }).click()

  await menu(page, 'Prêts')
  const card = page.getByTestId('loan-card-Crédit moto')
  await expect(card).toContainText('Organisme moto · Équipement moto')
  await expect(card.getByTestId('loan-remaining-count')).toContainText(/mensualité\(s\) restante\(s\) sur 24/)
  await expect(card.getByTestId('loan-gauge')).toBeVisible()
  await expect(card.getByTestId('loan-recurrence-status')).toHaveText('Récurrence à jour')
  await card.click()
  await expect(page.getByTestId('loan')).toContainText('Crédit · Crédit moto')
  expect(csp).toEqual([])
})
