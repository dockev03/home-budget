<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import { api } from '@/api/client'
import { ApiError, unwrap } from '@/api/errors'
import LoanDialog from '@/components/LoanDialog.vue'
import { useReferenceStore, type Account } from '@/stores/reference'
import { formatAmount, formatDate } from '@/utils/format'
import {
  contractLine,
  formatRate,
  recurrenceStatus,
  remainingInstallments,
  repaidPercent,
  type LoanList,
  type LoanOverview,
} from '@/utils/loans'

/**
 * Vue « Prêts » (A13) : les crédits saisis sur les comptes de crédit, avec leur jauge de remboursement, les
 * mensualités restantes, les taux, l'assurance, le coût et l'état de la récurrence des mensualités.
 */
const reference = useReferenceStore()
const data = ref<LoanList | null>(null)
const error = ref<string | null>(null)
const dialog = ref(false)
const selected = ref<Account | null>(null)

const inProgress = computed(() => data.value?.items.filter((l) => l.nextPaymentDate) ?? [])
const repaid = computed(() => data.value?.items.filter((l) => !l.nextPaymentDate) ?? [])

async function load() {
  error.value = null
  try {
    await reference.load(true)
    data.value = await unwrap(api.GET('/api/loans'))
  } catch (e) {
    error.value = e instanceof ApiError ? e.message : 'Chargement impossible.'
  }
}

function open(loan: LoanOverview) {
  selected.value = reference.accountById.get(loan.accountId) ?? null
  dialog.value = !!selected.value
}

const rateLabel = (l: LoanOverview) =>
  `${formatRate(l.annualRate)}${l.effectiveRate !== null && l.effectiveRate !== undefined ? ` · TAEG ${formatRate(l.effectiveRate)}` : ''}`

onMounted(load)
</script>

<template>
  <h1 class="text-h5 font-weight-bold mb-4">Prêts</h1>
  <v-alert v-if="error" type="error" variant="tonal" class="mb-4" :text="error" />

  <template v-if="data">
    <v-row class="mb-2">
      <v-col cols="12" sm="4">
        <v-card class="pa-4" data-testid="loans-remaining">
          <div class="text-caption text-medium-emphasis">Capital restant dû</div>
          <div class="text-h6">{{ formatAmount(data.remainingPrincipal) }}</div>
        </v-card>
      </v-col>
      <v-col cols="6" sm="4">
        <v-card class="pa-4" data-testid="loans-monthly">
          <div class="text-caption text-medium-emphasis">Mensualités par mois</div>
          <div class="text-h6">{{ formatAmount(data.monthlyPayments) }}</div>
        </v-card>
      </v-col>
      <v-col cols="6" sm="4">
        <v-card class="pa-4">
          <div class="text-caption text-medium-emphasis">Intérêts et assurance à venir</div>
          <div class="text-h6">{{ formatAmount(data.remainingCost) }}</div>
        </v-card>
      </v-col>
    </v-row>

    <v-card v-if="!data.items.length" class="pa-6 text-center text-medium-emphasis">
      Aucun prêt. Créez un compte de type « Crédit », puis saisissez ses conditions depuis la page Comptes.
      <div class="mt-2">
        <v-btn variant="text" color="primary" :to="{ name: 'accounts' }">Aller aux comptes</v-btn>
      </div>
    </v-card>

    <v-row>
      <v-col v-for="l in inProgress" :key="l.accountId" cols="12" md="6">
        <v-card class="h-100" :data-testid="`loan-card-${l.accountName}`" @click="open(l)">
          <v-card-item>
            <v-card-title class="text-wrap">{{ l.accountName }}</v-card-title>
            <v-card-subtitle v-if="contractLine(l)" class="text-wrap">{{ contractLine(l) }}</v-card-subtitle>
          </v-card-item>
          <v-card-text>
            <div class="d-flex align-center ga-4 mb-3">
              <v-progress-circular
                :model-value="repaidPercent(l)"
                :size="88"
                :width="10"
                color="primary"
                bg-color="surface-variant"
                data-testid="loan-gauge"
              >
                <div class="text-center">
                  <div class="text-subtitle-1 font-weight-bold">{{ repaidPercent(l) }} %</div>
                  <div class="text-caption text-medium-emphasis" style="line-height: 1">remboursé</div>
                </div>
              </v-progress-circular>
              <div>
                <div class="text-caption text-medium-emphasis">Capital restant dû</div>
                <div class="text-h6 font-weight-bold">{{ formatAmount(l.remainingPrincipal) }}</div>
                <div class="text-body-2" data-testid="loan-remaining-count">
                  {{ remainingInstallments(l) }} mensualité(s) restante(s) sur {{ l.durationMonths }}
                </div>
                <div class="text-caption text-medium-emphasis">jusqu'au {{ formatDate(l.endDate) }}</div>
              </div>
            </div>
            <v-progress-linear
              :model-value="(l.paidCount / l.durationMonths) * 100"
              color="primary"
              height="6"
              rounded
              class="mb-3"
              :aria-label="`${l.paidCount} mensualités payées sur ${l.durationMonths}`"
            />
            <v-table density="compact" class="loan-facts">
              <tbody>
                <tr>
                  <td>Prochaine mensualité</td>
                  <td class="text-right">
                    {{ formatAmount(l.nextPaymentAmount ?? 0) }} le {{ formatDate(l.nextPaymentDate!) }}
                  </td>
                </tr>
                <tr>
                  <td>Taux</td>
                  <td class="text-right">{{ rateLabel(l) }}</td>
                </tr>
                <tr>
                  <td>Assurance</td>
                  <td class="text-right">
                    <template v-if="l.monthlyInsurance > 0">
                      {{ formatAmount(l.monthlyInsurance) }} / mois · {{ formatAmount(l.totalInsurance) }} au
                      total
                    </template>
                    <template v-else>Aucune</template>
                  </td>
                </tr>
                <tr>
                  <td>Coût du crédit</td>
                  <td class="text-right">
                    {{ formatAmount(l.totalCost) }}
                    <span class="text-medium-emphasis">· {{ formatAmount(l.remainingCost) }} à venir</span>
                  </td>
                </tr>
                <tr>
                  <td>Prélèvement</td>
                  <td class="text-right">
                    {{
                      l.paymentAccountId ? (l.paymentAccountName ?? 'Compte non visible') : 'Non renseigné'
                    }}
                  </td>
                </tr>
              </tbody>
            </v-table>
            <v-chip
              class="mt-3"
              size="small"
              variant="tonal"
              :color="recurrenceStatus(l).color"
              data-testid="loan-recurrence-status"
            >
              {{ recurrenceStatus(l).text }}
            </v-chip>
          </v-card-text>
        </v-card>
      </v-col>
    </v-row>

    <v-expansion-panels v-if="repaid.length" class="mt-4">
      <v-expansion-panel :title="`Prêts remboursés (${repaid.length})`">
        <v-expansion-panel-text>
          <v-list>
            <v-list-item
              v-for="l in repaid"
              :key="l.accountId"
              :title="l.accountName"
              :subtitle="`${contractLine(l) ? `${contractLine(l)} · ` : ''}${formatAmount(l.principal)} remboursés le ${formatDate(l.endDate)} · coût ${formatAmount(l.totalCost)}`"
              @click="open(l)"
            />
          </v-list>
        </v-expansion-panel-text>
      </v-expansion-panel>
    </v-expansion-panels>
  </template>

  <LoanDialog v-model="dialog" :account="selected" @changed="load" />
</template>

<style scoped>
.loan-facts td {
  padding-inline: 0 !important;
}
</style>
