<script setup lang="ts">
import { computed, onMounted, ref, watch } from 'vue'
import { mdiCheckCircleOutline } from '@mdi/js'
import { api, type Schemas } from '@/api/client'
import { ApiError, unwrap } from '@/api/errors'
import { useAuthStore } from '@/stores/auth'
import { useReferenceStore } from '@/stores/reference'
import { useTransactionEditor } from '@/stores/transactionEditor'
import { checkAgeColor, checkAgeText, gapText, type PendingCheck } from '@/utils/checks'
import { formatDate, formatSignedAmount } from '@/utils/format'

/** Chèques non encaissés (B15) : un chèque est encaissé quand son opération est pointée. */
const auth = useAuthStore()
const reference = useReferenceStore()
const editor = useTransactionEditor()

const accountId = ref<string | null>(null)
const data = ref<Schemas['PendingChecksDto'] | null>(null)
/** Délai d'alerte choisi dans les notifications, pour colorer les chèques anciens. */
const alertDays = ref(30)
const loading = ref(false)
const clearing = ref<string | null>(null)
const error = ref<string | null>(null)

const accountItems = computed(() => reference.activeAccounts.map((a) => ({ value: a.id, title: a.name })))
const accountName = (id: string) => reference.accountById.get(id)?.name ?? 'Compte inconnu'
const showAccount = computed(() => !accountId.value)

async function load() {
  loading.value = true
  error.value = null
  try {
    data.value = await unwrap(
      api.GET('/api/checks/pending', { params: { query: { accountId: accountId.value ?? undefined } } }),
    )
  } catch (e) {
    error.value = e instanceof ApiError ? e.message : 'Chargement impossible.'
  } finally {
    loading.value = false
  }
}

async function loadAlertDays() {
  const { data: settings } = await api.GET('/api/notifications')
  if (settings) alertDays.value = settings.preferences.uncashedCheckDays
}

/** Encaissé : l'opération est pointée. */
async function cash(check: PendingCheck) {
  clearing.value = check.transactionId
  try {
    await unwrap(
      api.POST('/api/transactions/{id}/clear', {
        params: { path: { id: check.transactionId } },
        body: { isCleared: true },
      }),
    )
    await Promise.all([load(), reference.loadAccounts()])
  } catch (e) {
    error.value = e instanceof ApiError ? e.message : 'Pointage impossible.'
  } finally {
    clearing.value = null
  }
}

async function edit(check: PendingCheck) {
  const transaction = await unwrap(
    api.GET('/api/transactions/{id}', { params: { path: { id: check.transactionId } } }),
  )
  editor.open('edit', transaction)
}

watch(accountId, load)
watch(
  () => editor.revision,
  () => void load(),
)
onMounted(async () => {
  await reference.load()
  await Promise.all([load(), loadAlertDays()])
})
</script>

<template>
  <div class="d-flex align-center flex-wrap ga-2 mb-4">
    <h1 class="text-h5 font-weight-bold mr-auto">Chèques en attente</h1>
    <v-select
      v-model="accountId"
      :items="accountItems"
      label="Compte"
      clearable
      density="compact"
      hide-details
      style="max-width: 260px; min-width: 180px"
      data-testid="checks-account"
    />
  </div>

  <v-alert v-if="error" type="error" variant="tonal" class="mb-4" :text="error" />
  <p class="text-body-2 text-medium-emphasis mb-4">
    Chèques émis ou reçus dont l’opération n’est pas encore pointée. Pointez-les à l’encaissement, ou importez
    le relevé : un chèque du même numéro et du même montant est pointé automatiquement. Un chèque est valable
    un an et huit jours.
  </p>

  <v-row v-if="data?.accounts.length" dense class="mb-2">
    <v-col v-for="t in data.accounts" :key="t.accountId" cols="12" sm="6" md="4">
      <v-card variant="tonal" :data-testid="`checks-total-${t.accountId}`">
        <v-card-text>
          <div class="text-subtitle-2">{{ accountName(t.accountId) }}</div>
          <div class="text-body-2">{{ t.count }} chèque(s) en attente</div>
          <div v-if="t.issued" class="text-body-2">
            Émis : <strong>{{ formatSignedAmount(t.issued) }}</strong>
          </div>
          <div v-if="t.received" class="text-body-2">
            Reçus : <strong class="text-success">{{ formatSignedAmount(t.received) }}</strong>
          </div>
        </v-card-text>
      </v-card>
    </v-col>
  </v-row>

  <v-alert
    v-for="(gap, i) in data?.gaps ?? []"
    :key="`${gap.accountId}-${i}`"
    type="warning"
    variant="tonal"
    density="compact"
    class="mb-2"
    data-testid="check-gap"
  >
    {{ accountName(gap.accountId) }} : chèque(s) {{ gapText(gap) }} non saisi(s), entre le n°
    {{ gap.after }} et le n° {{ gap.before }}.
  </v-alert>

  <v-card v-if="loading && !data" class="pa-6 text-center">
    <v-progress-circular indeterminate />
  </v-card>
  <v-card v-else-if="!data?.items.length" class="pa-6 text-center text-medium-emphasis"
    >Aucun chèque en attente.</v-card
  >
  <v-card v-else>
    <v-list lines="two">
      <v-list-item
        v-for="c in data.items"
        :key="c.transactionId"
        :data-testid="`check-${c.checkNumber ?? c.transactionId}`"
        @click="edit(c)"
      >
        <v-list-item-title class="d-flex align-center flex-wrap ga-2">
          <span>Chèque {{ c.checkNumber ? `n° ${c.checkNumber}` : 'sans numéro' }}</span>
          <span v-if="c.payeeName || c.label" class="text-medium-emphasis">
            · {{ c.payeeName ?? c.label }}
          </span>
        </v-list-item-title>
        <v-list-item-subtitle>
          {{ formatDate(c.date) }}
          <template v-if="showAccount"> · {{ accountName(c.accountId) }}</template>
          ·
          <v-chip :color="checkAgeColor(c, alertDays)" size="x-small" variant="tonal">
            {{ checkAgeText(c) }}
          </v-chip>
        </v-list-item-subtitle>
        <template #append>
          <span class="font-weight-medium text-no-wrap mr-2" :class="c.amount > 0 ? 'text-success' : ''">
            {{ formatSignedAmount(c.amount) }}
          </span>
          <v-btn
            v-if="auth.canWrite"
            :icon="mdiCheckCircleOutline"
            variant="text"
            color="success"
            :loading="clearing === c.transactionId"
            :aria-label="`Chèque ${c.checkNumber ?? ''} encaissé`"
            title="Encaissé : pointer l’opération"
            @click.stop="cash(c)"
          />
        </template>
      </v-list-item>
    </v-list>
  </v-card>
</template>
