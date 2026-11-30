import { expect, test, type Page } from '@playwright/test'
import { login, watchCsp } from './helpers'

async function search(page: Page, label: string, option: string) {
  const field = page.getByRole('dialog').getByRole('combobox', { name: label })
  await field.locator('xpath=ancestor::div[contains(@class, "v-field ")][1]').click()
  await field.pressSequentially(option)
  await page
    .getByRole('listbox', { name: label })
    .getByRole('option')
    .filter({ hasText: new RegExp(`^${option}`) })
    .first()
    .click()
}

test.describe.serial('récurrences', () => {
  test('récurrence à valider, confirmation avec montant ajusté et prévision', async ({ page }, testInfo) => {
    test.skip(testInfo.project.name !== 'desktop', 'La récurrence est créée une seule fois.')
    const csp = watchCsp(page)
    await login(page)

    const drawer = page.locator('.v-navigation-drawer')
    await drawer.getByText('Récurrences', { exact: true }).click()
    await expect(page.getByRole('heading', { name: 'Récurrences' })).toBeVisible()

    // Première échéance aujourd'hui, en mode « à valider » : elle apparaît tout de suite dans « À valider ».
    await page.getByRole('button', { name: 'Nouvelle récurrence' }).click()
    const dialog = page.getByRole('dialog')
    await dialog.getByLabel('Libellé', { exact: true }).fill('Électricité')
    await dialog.getByLabel('Montant', { exact: true }).fill('45')
    await dialog.getByRole('radio', { name: /À valider/ }).check()
    await dialog.getByRole('button', { name: 'Enregistrer' }).click()
    await expect(dialog).toBeHidden()

    const item = page.getByRole('listitem').filter({ hasText: 'Électricité' })
    await expect(item).toContainText('Tous les mois')
    await expect(item).toContainText('-45,00')
    await expect(item).toContainText('1 à valider')

    await drawer.getByText('À valider', { exact: true }).click()
    await expect(page.getByRole('heading', { name: 'À valider' })).toBeVisible()
    const card = page.locator('.v-card').filter({ hasText: 'Électricité' })
    await card.getByRole('button', { name: 'Valider' }).click()
    await card.getByLabel('Montant réel').fill('47,30')
    await card.getByRole('button', { name: 'Confirmer' }).click()
    await expect(page.getByText('Aucune échéance à valider.')).toBeVisible()

    // L'opération est créée avec le montant réel.
    await drawer.getByText('Opérations', { exact: true }).click()
    await expect(page.getByRole('listitem').filter({ hasText: 'Électricité' }).first()).toContainText('47,30')

    // Accueil : prévision de fin de période et reste à vivre.
    await drawer.getByText('Accueil', { exact: true }).click()
    const forecast = page.getByTestId('forecast')
    await expect(forecast).toContainText('Fin de période')
    await expect(forecast).toContainText('Solde prévu')
    await expect(forecast).toContainText('Reste à vivre')
    expect(csp).toEqual([])
  })

  test('récurrence ventilée sur deux catégories (E11)', async ({ page }, testInfo) => {
    test.skip(testInfo.project.name !== 'desktop', 'La récurrence est créée une seule fois.')
    const csp = watchCsp(page)
    await login(page)

    const drawer = page.locator('.v-navigation-drawer')
    await drawer.getByText('Récurrences', { exact: true }).click()
    await page.getByRole('button', { name: 'Nouvelle récurrence' }).click()
    const dialog = page.getByRole('dialog')
    await dialog.getByLabel('Libellé', { exact: true }).fill('Mutuelle santé')
    await dialog.getByLabel('Montant', { exact: true }).fill('90')
    // Première échéance dans un mois : aucune opération créée, les soldes des specs suivantes ne bougent pas.
    const start = new Date()
    start.setMonth(start.getMonth() + 1)
    await dialog.getByLabel('Première échéance').fill(start.toISOString().slice(0, 10))
    await dialog.getByRole('radio', { name: /À valider/ }).check()
    await dialog.getByTestId('recurrence-split-toggle').click()
    await search(page, 'Catégorie 1', 'Courses')
    await dialog.getByLabel('Montant', { exact: true }).nth(1).fill('60')
    await search(page, 'Catégorie 2', 'Chien')
    await dialog.getByLabel('Montant', { exact: true }).nth(2).click()
    await expect(dialog.getByLabel('Montant', { exact: true }).nth(2)).toHaveValue('30')
    // Le reste proposé à l'entrée dans la ligne 1 a été remplacé par la saisie, pas complété.
    await expect(dialog.getByLabel('Montant', { exact: true }).nth(1)).toHaveValue('60')
    await dialog.getByRole('button', { name: 'Enregistrer' }).click()
    await expect(dialog).toBeHidden()

    const item = page.getByRole('listitem').filter({ hasText: 'Mutuelle santé' })
    await expect(item).toContainText('Ventilée : Courses, Chien')

    // Rouverte : la ventilation est conservée.
    await item.click()
    await expect(dialog.getByTestId('split-lines')).toBeVisible()
    await expect(dialog.getByLabel('Montant', { exact: true }).nth(1)).toHaveValue('60')
    await expect(dialog.getByLabel('Montant', { exact: true }).nth(2)).toHaveValue('30')
    await expect(dialog.getByTestId('split-remaining')).toContainText('Tout est réparti')
    await dialog.getByRole('button', { name: 'Annuler' }).click()
    expect(csp).toEqual([])
  })
})
