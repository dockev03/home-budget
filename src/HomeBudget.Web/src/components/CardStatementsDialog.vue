<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import { mdiLockOutline } from '@mdi/js'
import { api } from '@/api/client'
import { ApiError, unwrap } from '@/api/errors'
import { useReferenceStore, type Account } from '@/stores/reference'
import { dayTitle, type CardStatementList } from '@/utils/cards'
import { formatAmount, formatDate } from '@/utils/format'

/**
 * Relevés d'une carte à débit différé (A10) : le cycle en cours, puis chaque cycle clôturé avec le montant débité du
 * compte courant. Un débit pointé, rapproché ou modifié à la main ne suit plus les achats saisis en retard.
 */
const props = defineProps<{ account: Account | null }>()
const visible = defineModel<boolean>({ required: true })

const reference = useReferenceStore()
const data = ref<CardStatementList | null>(null)
const loading = ref(false)
const error = ref<string | null>(null)

const title = computed(() => (props.account ? `Relevés · ${props.account.name}` : 'Relevés'))
const debitAccountName = computed(() =>
  data.value ? (reference.accountById.get(data.value.debitAccountId)?.name ?? '') : '',
)
const schedule = computed(() => {
  const a = props.account
  if (a?.cardCutoffDay == null || a.cardDebitDay == null) return ''
  return `Arrêté : ${dayTitle(a.cardCutoffDay).toLowerCase()} · débit : ${dayTitle(a.cardDebitDay).toLowerCase()}`
})

watch(visible, async (open) => {
  if (!open || !props.account) return
  data.value = null
  error.value = null
  loading.value = true
  try {
    data.value = await unwrap(
      api.GET('/api/accounts/{id}/card-statements', { params: { path: { id: props.account.id } } }),
    )
  } catch (e) {
    error.value = e instanceof ApiError ? e.message : 'Chargement impossible.'
  } finally {
    loading.value = false
  }
})
</script>

<template>
  <v-dialog v-model="visible" max-width="640" scrollable>
    <v-card :title="title" :subtitle="schedule">
      <v-card-text>
        <v-alert v-if="error" type="error" variant="tonal" class="mb-4" :text="error" />
        <v-progress-linear v-if="loading" indeterminate class="mb-4" />
        <template v-if="data">
          <v-card variant="tonal" color="primary" class="mb-4" data-testid="open-cycle">
            <v-card-text>
              <div class="text-subtitle-2">
                Cycle en cours : du {{ formatDate(data.openCycle.cycleStart) }} au
                {{ formatDate(data.openCycle.cycleEnd) }}
              </div>
              <div class="d-flex align-center mt-1">
                <span
                  >Débit prévu le {{ formatDate(data.openCycle.debitDate) }} sur {{ debitAccountName }}</span
                >
                <v-spacer />
                <span class="text-h6 font-weight-bold">{{ formatAmount(data.openCycle.amount) }}</span>
              </div>
            </v-card-text>
          </v-card>

          <v-alert
            v-if="data.items.length === 0"
            type="info"
            variant="tonal"
            text="Aucun cycle clôturé pour l'instant : le premier débit sera créé le lendemain de l'arrêté."
          />
          <v-table v-else density="compact">
            <thead>
              <tr>
                <th>Cycle</th>
                <th>Débit le</th>
                <th class="text-right">Montant</th>
              </tr>
            </thead>
            <tbody>
              <tr v-for="s in data.items" :key="s.id">
                <td>{{ formatDate(s.cycleStart) }} → {{ formatDate(s.cycleEnd) }}</td>
                <td>{{ formatDate(s.debitDate) }}</td>
                <td class="text-right text-no-wrap">
                  <v-icon
                    v-if="s.isLocked"
                    :icon="mdiLockOutline"
                    size="x-small"
                    class="mr-1"
                    title="Débit pointé, rapproché ou modifié : il ne suit plus les achats saisis en retard."
                  />
                  {{ formatAmount(s.amount) }}
                </td>
              </tr>
            </tbody>
          </v-table>
          <p class="text-caption text-medium-emphasis mt-3">
            Chaque débit est un virement de {{ debitAccountName }} vers la carte, neutre pour le budget : les
            achats comptent au mois où ils sont faits.
          </p>
        </template>
      </v-card-text>
      <v-card-actions>
        <v-spacer />
        <v-btn @click="visible = false">Fermer</v-btn>
      </v-card-actions>
    </v-card>
  </v-dialog>
</template>
