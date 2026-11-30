<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import {
  mdiBankOutline,
  mdiCheck,
  mdiContentCopy,
  mdiDeleteOutline,
  mdiEyeOffOutline,
  mdiEyeOutline,
  mdiImageEditOutline,
  mdiPencil,
} from '@mdi/js'
import { api, type Schemas } from '@/api/client'
import { ifMatch } from '@/api/concurrency'
import { ApiError, unwrap } from '@/api/errors'
import TransactionAttachments from '@/components/TransactionAttachments.vue'
import type { Account } from '@/stores/reference'
import {
  LOGO_MAX_BYTES,
  accountLogoUrl,
  formatIbanInput,
  ibanChecksumValid,
  maskedIban,
  resizeLogo,
} from '@/utils/bank'

/**
 * Banque d'un compte (A11) : logo, coordonnées bancaires (IBAN masqué par défaut, RIB déduit d'un IBAN français) et
 * documents (RIB, contrat…). L'IBAN complet n'est chargé qu'à l'ouverture de cette fenêtre.
 */
const visible = defineModel<boolean>({ required: true })
const props = defineProps<{ account: Account | null; canWrite: boolean }>()
const emit = defineEmits<{ changed: [] }>()

type BankDetails = Schemas['BankDetailsDto']

const details = ref<BankDetails | null>(null)
const loading = ref(false)
const saving = ref(false)
const error = ref<string | null>(null)
const editing = ref(false)
const showIban = ref(false)
const copied = ref<string | null>(null)
const logoInput = ref<HTMLInputElement | null>(null)
const logoUpdatedAt = ref<string | null>(null)
const form = ref({ bankName: '', holderName: '', iban: '', bic: '', address: '' })

const logoSrc = computed(() => (props.account ? accountLogoUrl(props.account.id, logoUpdatedAt.value) : null))
const hasDetails = computed(
  () =>
    !!details.value &&
    !!(
      details.value.bankName ||
      details.value.holderName ||
      details.value.iban ||
      details.value.bic ||
      details.value.address
    ),
)
const ibanRules = [
  (v: string) => !v.trim() || ibanChecksumValid(v) || 'Clé de l’IBAN incorrecte : vérifiez la saisie.',
]
const bicRules = [
  (v: string) =>
    !v.trim() || /^[A-Za-z]{6}[A-Za-z0-9]{2}([A-Za-z0-9]{3})?$/.test(v.trim()) || 'BIC : 8 ou 11 caractères.',
]

watch(visible, async (open) => {
  if (!open || !props.account) return
  error.value = null
  editing.value = false
  showIban.value = false
  copied.value = null
  details.value = null
  logoUpdatedAt.value = props.account.logoUpdatedAt ?? null
  loading.value = true
  try {
    details.value = await unwrap(
      api.GET('/api/accounts/{id}/bank', { params: { path: { id: props.account.id } } }),
    )
  } catch (e) {
    error.value = e instanceof ApiError ? e.message : 'Chargement impossible.'
  } finally {
    loading.value = false
  }
})

function startEdit() {
  const d = details.value
  form.value = {
    bankName: d?.bankName ?? '',
    holderName: d?.holderName ?? '',
    iban: d?.iban ? formatIbanInput(d.iban) : '',
    bic: d?.bic ?? '',
    address: d?.address ?? '',
  }
  error.value = null
  editing.value = true
}

async function save() {
  if (!props.account || !details.value) return
  saving.value = true
  error.value = null
  try {
    details.value = await unwrap(
      api.PUT('/api/accounts/{id}/bank', {
        params: { path: { id: props.account.id } },
        headers: ifMatch(details.value.version),
        body: {
          bankName: form.value.bankName || null,
          holderName: form.value.holderName || null,
          iban: form.value.iban || null,
          bic: form.value.bic || null,
          address: form.value.address || null,
        },
      }),
    )
    editing.value = false
    emit('changed')
  } catch (e) {
    error.value = e instanceof ApiError ? e.message : 'Enregistrement impossible.'
  } finally {
    saving.value = false
  }
}

async function copy(label: string, value: string | null | undefined) {
  if (!value) return
  try {
    await navigator.clipboard.writeText(value)
    copied.value = label
  } catch {
    error.value = 'Copie impossible : le navigateur l’a refusée.'
  }
}

async function chooseLogo(event: Event) {
  const target = event.target as HTMLInputElement
  const file = target.files?.[0]
  target.value = ''
  if (!file || !props.account) return
  let logo: Blob
  try {
    logo = await resizeLogo(file)
  } catch {
    error.value = 'Cette image ne peut pas être lue par le navigateur. Essayez un fichier PNG ou JPEG.'
    return
  }
  if (logo.size > LOGO_MAX_BYTES) {
    error.value = 'Le logo reste trop lourd une fois réduit.'
    return
  }
  saving.value = true
  error.value = null
  try {
    await unwrap(
      api.PUT('/api/accounts/{id}/logo', {
        params: { path: { id: props.account.id } },
        body: logo as unknown as string,
        bodySerializer: (body) => body as unknown as BodyInit,
        headers: { 'Content-Type': logo.type },
      }),
    )
    logoUpdatedAt.value = new Date().toISOString()
    emit('changed')
  } catch (e) {
    error.value = e instanceof ApiError ? e.message : 'Envoi impossible.'
  } finally {
    saving.value = false
  }
}

async function removeLogo() {
  if (!props.account) return
  saving.value = true
  error.value = null
  try {
    await unwrap(api.DELETE('/api/accounts/{id}/logo', { params: { path: { id: props.account.id } } }))
    logoUpdatedAt.value = null
    emit('changed')
  } catch (e) {
    error.value = e instanceof ApiError ? e.message : 'Suppression impossible.'
  } finally {
    saving.value = false
  }
}
</script>

<template>
  <v-dialog v-model="visible" max-width="560" scrollable>
    <v-card v-if="account" data-testid="account-bank-dialog">
      <v-card-title class="d-flex align-center ga-3 pt-4">
        <v-avatar
          :color="logoSrc ? undefined : (account.color ?? 'primary')"
          variant="tonal"
          size="48"
          rounded="lg"
        >
          <v-img v-if="logoSrc" :src="logoSrc" :alt="`Logo de ${account.name}`" />
          <v-icon v-else :icon="mdiBankOutline" />
        </v-avatar>
        <div class="text-truncate">
          <div>{{ account.name }}</div>
          <div v-if="details?.bankName" class="text-body-2 text-medium-emphasis">{{ details.bankName }}</div>
        </div>
      </v-card-title>

      <v-card-text>
        <v-alert v-if="error" type="error" variant="tonal" class="mb-3" :text="error" />
        <v-progress-linear v-if="loading" indeterminate color="primary" class="mb-3" />

        <!-- Logo -->
        <div v-if="canWrite" class="d-flex align-center flex-wrap ga-2 mb-4">
          <input
            ref="logoInput"
            type="file"
            accept="image/png,image/jpeg,image/webp,image/*"
            class="d-none"
            data-testid="logo-input"
            @change="chooseLogo"
          />
          <v-btn
            :prepend-icon="mdiImageEditOutline"
            variant="tonal"
            size="small"
            :loading="saving && !editing"
            @click="logoInput?.click()"
            >{{ logoSrc ? 'Changer le logo' : 'Ajouter un logo' }}</v-btn
          >
          <v-btn
            v-if="logoSrc"
            :prepend-icon="mdiDeleteOutline"
            variant="text"
            size="small"
            color="error"
            :disabled="saving"
            @click="removeLogo"
            >Retirer</v-btn
          >
          <span class="text-caption text-medium-emphasis">Réduit à 128 pixels, proportions conservées.</span>
        </div>

        <!-- Coordonnées : consultation -->
        <template v-if="details && !editing">
          <div class="d-flex align-center mb-1">
            <span class="text-subtitle-2">Coordonnées bancaires</span>
            <v-spacer />
            <v-btn
              v-if="canWrite"
              :prepend-icon="mdiPencil"
              variant="text"
              size="small"
              data-testid="bank-edit"
              @click="startEdit"
              >Modifier</v-btn
            >
          </div>
          <p v-if="!hasDetails" class="text-caption text-medium-emphasis">
            Aucune. Banque, titulaire, IBAN, BIC et adresse de l’agence.
          </p>
          <v-table v-else density="compact" class="bank-table">
            <tbody>
              <tr v-if="details.holderName">
                <th>Titulaire</th>
                <td>{{ details.holderName }}</td>
                <td />
              </tr>
              <tr v-if="details.iban">
                <th>IBAN</th>
                <td class="font-monospace" data-testid="bank-iban">
                  {{ showIban ? details.formattedIban : maskedIban(details.iban.slice(-4)) }}
                </td>
                <td class="text-no-wrap text-right">
                  <v-btn
                    :icon="showIban ? mdiEyeOffOutline : mdiEyeOutline"
                    variant="text"
                    size="small"
                    :aria-label="showIban ? 'Masquer l’IBAN' : 'Afficher l’IBAN'"
                    data-testid="bank-iban-toggle"
                    @click="showIban = !showIban"
                  />
                  <v-btn
                    :icon="copied === 'iban' ? mdiCheck : mdiContentCopy"
                    variant="text"
                    size="small"
                    aria-label="Copier l’IBAN"
                    @click="copy('iban', details.iban)"
                  />
                </td>
              </tr>
              <tr v-if="details.bic">
                <th>BIC</th>
                <td class="font-monospace">{{ details.bic }}</td>
                <td class="text-right">
                  <v-btn
                    :icon="copied === 'bic' ? mdiCheck : mdiContentCopy"
                    variant="text"
                    size="small"
                    aria-label="Copier le BIC"
                    @click="copy('bic', details.bic)"
                  />
                </td>
              </tr>
              <tr v-if="details.rib && showIban" data-testid="bank-rib">
                <th>RIB</th>
                <td colspan="2" class="font-monospace">
                  <span title="Code banque">{{ details.rib.bankCode }}</span>
                  · <span title="Code guichet">{{ details.rib.branchCode }}</span> ·
                  <span title="Numéro de compte">{{ details.rib.accountNumber }}</span>
                  · <span title="Clé RIB">{{ details.rib.key }}</span>
                </td>
              </tr>
              <tr v-if="details.address">
                <th>Agence</th>
                <td colspan="2" class="address">{{ details.address }}</td>
              </tr>
            </tbody>
          </v-table>
        </template>

        <!-- Coordonnées : saisie -->
        <v-form v-else-if="details && editing" @submit.prevent="save">
          <div class="text-subtitle-2 mb-2">Coordonnées bancaires</div>
          <v-text-field v-model="form.bankName" label="Banque" maxlength="100" density="comfortable" />
          <v-text-field v-model="form.holderName" label="Titulaire" maxlength="100" density="comfortable" />
          <v-text-field
            :model-value="form.iban"
            label="IBAN"
            class="font-monospace"
            maxlength="42"
            autocomplete="off"
            spellcheck="false"
            density="comfortable"
            :rules="ibanRules"
            data-testid="bank-iban-input"
            @update:model-value="(v: string) => (form.iban = formatIbanInput(v))"
          />
          <v-text-field
            v-model="form.bic"
            label="BIC"
            maxlength="11"
            autocomplete="off"
            spellcheck="false"
            density="comfortable"
            :rules="bicRules"
          />
          <v-textarea
            v-model="form.address"
            label="Adresse de l’agence"
            rows="3"
            auto-grow
            maxlength="300"
            density="comfortable"
          />
          <div class="d-flex justify-end ga-2">
            <v-btn :disabled="saving" @click="editing = false">Annuler</v-btn>
            <v-btn type="submit" color="primary" variant="flat" :loading="saving" data-testid="bank-save"
              >Enregistrer</v-btn
            >
          </div>
        </v-form>

        <v-divider class="my-4" />
        <TransactionAttachments :account-id="account.id" :can-write="canWrite" />
      </v-card-text>

      <v-card-actions>
        <v-spacer />
        <v-btn @click="visible = false">Fermer</v-btn>
      </v-card-actions>
    </v-card>
  </v-dialog>
</template>

<style scoped>
.bank-table th {
  width: 7rem;
  font-weight: 500;
  white-space: nowrap;
  vertical-align: top;
  padding-top: 8px !important;
}
.bank-table td {
  word-break: break-all;
}
.address {
  white-space: pre-line;
  word-break: normal !important;
}
</style>
