import { expect, test, type Page } from '@playwright/test'
import { login, watchCsp } from './helpers'

const menu = (page: Page, title: string) => page.locator('.v-navigation-drawer').getByText(title, { exact: true }).click()

// Petit logo PNG (48 × 32, paysage) : réduit par le navigateur, proportions conservées.
const logo = Buffer.from(
  'iVBORw0KGgoAAAANSUhEUgAAADAAAAAgCAIAAADbtmxLAAAAkklEQVR42u3OYWbCAQCH4f9xIiIiIiJijIjIGxERY0TEiIiIiIiIGDFiRHSH91jdok+/5wRPYQnLWMEq1rCODWxiC9vYwQ/8xC72sI8DHOIIxzjBKX7hN85wjgv8wSWucI0b3OIO93jAI57wjBf8xSv+4Q3/8Y4PfFIklFBCCSWUUEIJJZRQQgkllFBCCSX0ztALVLBjiAW8RJ0AAAAASUVORK5CYII=',
  'base64',
)

// Après « vues-credits-rapports » (ordre alphabétique) : le compte « Prêt auto » existe.
test('banque d’un compte : logo, coordonnées (IBAN masqué) et RIB en document', async ({ page }, testInfo) => {
  test.skip(testInfo.project.name !== 'desktop', 'Les données sont créées une seule fois.')
  const csp = watchCsp(page)
  await login(page)
  await menu(page, 'Comptes')
  await page.getByRole('button', { name: 'Banque de Prêt auto' }).click()
  const dialog = page.getByTestId('account-bank-dialog')

  // Logo.
  await dialog.getByTestId('logo-input').setInputFiles({ name: 'banque.png', mimeType: 'image/png', buffer: logo })
  await expect(dialog.getByRole('button', { name: 'Changer le logo' })).toBeVisible()

  // Coordonnées : une faute de frappe est signalée avant l'envoi.
  await dialog.getByTestId('bank-edit').click()
  await dialog.getByLabel('Banque', { exact: true }).fill('Banque Exemple')
  await dialog.getByLabel('Titulaire').fill('M. et Mme Martin')
  await dialog.getByLabel('IBAN').fill('fr76 3000 6000 0112 3456 7890 188')
  await expect(dialog.getByText('Clé de l’IBAN incorrecte')).toBeVisible()
  await dialog.getByLabel('IBAN').fill('fr7630006000011234567890189')
  await expect(dialog.getByLabel('IBAN')).toHaveValue('FR76 3000 6000 0112 3456 7890 189')
  await dialog.getByLabel('BIC').fill('BNPAFRPP')
  await dialog.getByLabel('Adresse de l’agence').fill('1 rue de la Paix\n75002 Paris')
  await dialog.getByTestId('bank-save').click()

  // IBAN masqué par défaut, affiché à la demande avec le RIB.
  await expect(dialog.getByTestId('bank-iban')).toHaveText('•••• 0189')
  await expect(dialog.getByTestId('bank-rib')).toHaveCount(0)
  await dialog.getByTestId('bank-iban-toggle').click()
  await expect(dialog.getByTestId('bank-iban')).toHaveText('FR76 3000 6000 0112 3456 7890 189')
  await expect(dialog.getByTestId('bank-rib')).toContainText('30006')

  // Document : le RIB en PDF.
  await dialog.getByTestId('attachment-input').setInputFiles({
    name: 'RIB.pdf',
    mimeType: 'application/pdf',
    buffer: Buffer.from('%PDF-1.7\nRIB'),
  })
  await expect(dialog.getByTestId('attachments')).toContainText('RIB.pdf')
  await dialog.getByRole('button', { name: 'Fermer' }).click()

  // Dans la liste : logo et résumé, sans l'IBAN complet.
  const row = page.locator('.v-list-item').filter({ hasText: 'Prêt auto' })
  await expect(row.getByTestId('account-logo').locator('img')).toHaveAttribute('src', /\/api\/accounts\/.+\/logo\?v=/)
  await expect(row.getByTestId('bank-summary')).toHaveText('Banque Exemple · •••• 0189')
  expect(csp).toEqual([])
})
