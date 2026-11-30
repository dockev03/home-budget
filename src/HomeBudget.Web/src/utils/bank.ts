/** Coordonnées bancaires et logo des comptes (A11). */

/** Côté maximal du logo envoyé, en pixels : net sur un écran haute densité, quelques Ko. */
export const LOGO_SIZE = 128

/** Plafond accepté par le serveur (128 Kio). */
export const LOGO_MAX_BYTES = 128 * 1024

/** Adresse du logo ; la date sert de version, pour ne pas réafficher l'ancienne copie gardée hors ligne. */
export function accountLogoUrl(accountId: string, logoUpdatedAt: string | null | undefined): string | null {
  return logoUpdatedAt
    ? `/api/accounts/${encodeURIComponent(accountId)}/logo?v=${encodeURIComponent(logoUpdatedAt)}`
    : null
}

/** « •••• 0189 » : reconnaître le compte sans afficher l'IBAN. */
export function maskedIban(last4: string | null | undefined): string | null {
  return last4 ? `•••• ${last4}` : null
}

/** « Banque Exemple · •••• 0189 », sous le nom du compte. */
export function bankSummary(
  bankName: string | null | undefined,
  last4: string | null | undefined,
): string | null {
  const parts = [bankName?.trim(), maskedIban(last4)].filter((p): p is string => !!p)
  return parts.length > 0 ? parts.join(' · ') : null
}

/** Saisie de l'IBAN : majuscules, groupes de quatre caractères (les autres caractères sont retirés). */
export function formatIbanInput(value: string): string {
  const compact = value.toUpperCase().replace(/[^A-Z0-9]/g, '')
  return compact.replace(/(.{4})(?=.)/g, '$1 ')
}

/**
 * Clé de l'IBAN (modulo 97, ISO 13616), pour signaler une faute de frappe avant l'envoi. Le serveur fait le contrôle
 * complet (longueur par pays).
 */
export function ibanChecksumValid(value: string): boolean {
  const iban = value.toUpperCase().replace(/[\s-]/g, '')
  if (!/^[A-Z]{2}\d{2}[A-Z0-9]{1,30}$/.test(iban)) return false
  const rearranged = iban.slice(4) + iban.slice(0, 4)
  let remainder = 0
  for (const char of rearranged) {
    const digits = /\d/.test(char) ? char : String(char.charCodeAt(0) - 55)
    for (const digit of digits) remainder = (remainder * 10 + Number(digit)) % 97
  }
  return remainder === 1
}

/** Taille du logo une fois réduit pour tenir dans un carré de `max` pixels, sans agrandir ni déformer. */
export function fitWithin(width: number, height: number, max: number): { width: number; height: number } {
  const scale = Math.min(1, max / Math.max(width, height))
  return { width: Math.max(1, Math.round(width * scale)), height: Math.max(1, Math.round(height * scale)) }
}

function toBlob(canvas: HTMLCanvasElement, type: string, quality?: number): Promise<Blob | null> {
  return new Promise((resolve) => canvas.toBlob(resolve, type, quality))
}

/**
 * Réduit le logo choisi pour tenir dans {@link LOGO_SIZE} pixels, proportions conservées (un logo est souvent plus
 * large que haut) et transparence gardée : WebP, ou PNG si le navigateur ne sait pas écrire le WebP.
 * Rejette si l'image ne peut pas être lue (format inconnu du navigateur, SVG…).
 */
export async function resizeLogo(file: Blob): Promise<Blob> {
  const bitmap = await createImageBitmap(file)
  try {
    const size = fitWithin(bitmap.width, bitmap.height, LOGO_SIZE)
    const canvas = document.createElement('canvas')
    canvas.width = size.width
    canvas.height = size.height
    const context = canvas.getContext('2d')
    if (!context) throw new Error('Canvas indisponible.')
    context.imageSmoothingQuality = 'high'
    context.drawImage(bitmap, 0, 0, size.width, size.height)
    const webp = await toBlob(canvas, 'image/webp', 0.9)
    if (webp?.type === 'image/webp') return webp
    const png = await toBlob(canvas, 'image/png')
    if (!png) throw new Error('Conversion impossible.')
    return png
  } finally {
    bitmap.close()
  }
}
