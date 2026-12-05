<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import { api } from '@/api/client'
import { ifMatch } from '@/api/concurrency'
import { ApiError, unwrap } from '@/api/errors'
import { useAuthStore } from '@/stores/auth'
import { useReferenceStore, type Account } from '@/stores/reference'
import { formatAmount, formatDate, parseAmount, todayIso } from '@/utils/format'
import {
  contractLine,
  durationLabel,
  formatRate,
  loanSummary,
  parseRate,
  remainingInstallments,
  repaidPercent,
  yearTotals,
  type Loan,
} from '@/utils/loans'
import { required } from '@/utils/rules'

/**
 * Crédit (A8, A13) : conditions d'un compte de crédit (capital, taux, durée, assurance) et de son contrat (prêteur,
 * référence, objet, TAEG, frais, compte de prélèvement), tableau d'amortissement, capital restant dû et récurrence
 * des mensualités.
 */
const props = defineProps<{ account: Account | null }>()
const visible = defineModel<boolean>({ required: true })
const emit = defineEmits<{ changed: [] }>()

const auth = useAuthStore()
const reference = useReferenceStore()
const loan = ref<Loan | null>(null)
const creatingRecurrence = ref(false)
const byYear = ref(false)
const recurrences = ref<{ title: string; value: string }[]>([])
const loading = ref(false)
const editing = ref(false)
const saving = ref(false)
const valid = ref(false)
const error = ref<string | null>(null)
const confirmDelete = ref(false)
const showAll = ref(false)
const emptyForm = () => ({
  principal: '',
  rate: '',
  months: '',
  firstPaymentDate: todayIso(),
  insurance: '0',
  lender: '',
  reference: '',
  purpose: '',
  effectiveRate: '',
  fees: '0',
  paymentAccountId: null as string | null,
  recurrenceId: null as string | null,
})
const form = ref(emptyForm())

const today = todayIso()
const title = computed(() => (props.account ? `Crédit · ${props.account.name}` : 'Crédit'))
const amountRule = (v: string) => {
  const amount = parseAmount(v)
  return (amount !== null && amount >= 0) || 'Montant positif, 2 décimales au plus.'
}
const principalRule = (v: string) => (parseAmount(v) ?? 0) > 0 || 'Capital positif requis.'
const rateRule = (v: string) => parseRate(v) !== null || 'Taux de 0 à 100 %, 4 décimales au plus.'
const monthsRule = (v: string) => (/^\d+$/.test(v.trim()) && +v >= 1 && +v <= 600) || 'De 1 à 600 mois.'
const optionalRateRule = (v: string) => !v.trim() || rateRule(v)
const decimal = (n: number) => String(n).replace('.', ',')

/** Comptes courants qui peuvent porter le prélèvement des mensualités (A13). */
const paymentAccounts = computed(() =>
  reference.accounts
    .filter((a) => a.type === 'Checking' && (!a.isArchived || a.id === form.value.paymentAccountId))
    .map((a) => ({ title: a.name, value: a.id })),
)
const years = computed(() => yearTotals(loan.value?.schedule ?? []))
const nextNumber = computed(() => loan.value?.schedule.find((i) => i.date > today)?.number ?? null)
const canCreateRecurrence = computed(
  () =>
    auth.canWrite &&
    !!loan.value?.paymentAccountId &&
    !!loan.value.nextPaymentDate &&
    !loan.value.recurrenceId,
)

/** Les 12 mensualités autour d'aujourd'hui, ou tout le tableau. */
const rows = computed(() => {
  const schedule = loan.value?.schedule ?? []
  if (showAll.value) return schedule
  const next = schedule.findIndex((i) => i.date > today)
  const from = Math.max(0, (next === -1 ? schedule.length : next) - 3)
  return schedule.slice(from, from + 12)
})

function fill(l: Loan | null) {
  form.value = l
    ? {
        principal: decimal(l.principal),
        rate: decimal(l.annualRate),
        months: String(l.durationMonths),
        firstPaymentDate: l.firstPaymentDate,
        insurance: decimal(l.monthlyInsurance),
        lender: l.lender ?? '',
        reference: l.reference ?? '',
        purpose: l.purpose ?? '',
        effectiveRate:
          l.effectiveRate === null || l.effectiveRate === undefined ? '' : decimal(l.effectiveRate),
        fees: decimal(l.fees),
        paymentAccountId: l.paymentAccountId ?? null,
        recurrenceId: l.recurrenceId ?? null,
      }
    : { ...emptyForm(), principal: decimal(Math.abs(props.account?.initialBalance ?? 0)) }
}

/** Récurrences qui peuvent porter les mensualités : les virements vers ce compte, puis les autres. */
async function loadRecurrences() {
  const { data } = await api.GET('/api/recurrences')
  const accountId = props.account?.id
  recurrences.value = (data ?? [])
    .slice()
    .sort((a, b) => Number(b.toAccountId === accountId) - Number(a.toAccountId === accountId))
    .map((r) => ({ title: r.label, value: r.id }))
}

function cancelEdit() {
  editing.value = false
  fill(loan.value)
}

async function load() {
  if (!props.account) return
  loading.value = true
  error.value = null
  const { data, response } = await api.GET('/api/accounts/{accountId}/loan', {
    params: { path: { accountId: props.account.id } },
  })
  loading.value = false
  if (response.status === 404) {
    loan.value = null
  } else if (data) {
    loan.value = data
  } else {
    error.value = 'Chargement impossible.'
  }
  editing.value = !loan.value && auth.canWrite
  fill(loan.value)
}

watch(editing, (on) => {
  if (on) void loadRecurrences()
})

watch(visible, (open) => {
  if (!open) return
  loan.value = null
  confirmDelete.value = false
  showAll.value = false
  byYear.value = false
  void reference.load()
  void load()
})

async function save() {
  if (!valid.value || !props.account) return
  saving.value = true
  error.value = null
  try {
    loan.value = await unwrap(
      api.PUT('/api/accounts/{accountId}/loan', {
        params: { path: { accountId: props.account.id } },
        headers: loan.value ? ifMatch(loan.value.version) : {},
        body: {
          principal: parseAmount(form.value.principal) ?? 0,
          annualRate: parseRate(form.value.rate) ?? 0,
          durationMonths: Number(form.value.months),
          firstPaymentDate: form.value.firstPaymentDate,
          monthlyInsurance: parseAmount(form.value.insurance) ?? 0,
          lender: form.value.lender.trim() || null,
          reference: form.value.reference.trim() || null,
          purpose: form.value.purpose.trim() || null,
          effectiveRate: form.value.effectiveRate.trim() ? parseRate(form.value.effectiveRate) : null,
          fees: parseAmount(form.value.fees) ?? 0,
          paymentAccountId: form.value.paymentAccountId,
          recurrenceId: form.value.recurrenceId,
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

/** Crée la récurrence des mensualités restantes (A13) : virement du compte de prélèvement vers le crédit. */
async function createRecurrence() {
  if (!props.account || !loan.value) return
  creatingRecurrence.value = true
  error.value = null
  try {
    loan.value = await unwrap(
      api.POST('/api/accounts/{accountId}/loan/recurrence', {
        params: { path: { accountId: props.account.id } },
        headers: ifMatch(loan.value.version),
      }),
    )
    emit('changed')
  } catch (e) {
    error.value = e instanceof ApiError ? e.message : 'Création de la récurrence impossible.'
  } finally {
    creatingRecurrence.value = false
  }
}

async function remove() {
  if (!props.account || !loan.value) return
  if (!confirmDelete.value) {
    confirmDelete.value = true
    return
  }
  error.value = null
  try {
    await unwrap(
      api.DELETE('/api/accounts/{accountId}/loan', {
        params: { path: { accountId: props.account.id } },
        headers: ifMatch(loan.value.version),
      }),
    )
    loan.value = null
    confirmDelete.value = false
    editing.value = true
    fill(null)
    emit('changed')
  } catch (e) {
    error.value = e instanceof ApiError ? e.message : 'Suppression impossible.'
  }
}
</script>

<template>
  <v-dialog v-model="visible" max-width="720" scrollable>
    <v-card :title="title" data-testid="loan">
      <v-card-text>
        <v-alert v-if="error" type="error" variant="tonal" class="mb-4" :text="error" />
        <v-progress-linear v-if="loading" indeterminate class="mb-2" />

        <template v-if="loan && !editing">
          <v-row dense class="mb-2">
            <v-col cols="6" sm="3">
              <div class="text-caption text-medium-emphasis">Capital restant dû</div>
              <div class="text-h6 font-weight-bold" data-testid="loan-remaining">
                {{ formatAmount(loan.remainingPrincipal) }}
              </div>
            </v-col>
            <v-col cols="6" sm="3">
              <div class="text-caption text-medium-emphasis">Mensualité</div>
              <div class="text-h6" data-testid="loan-payment">
                {{ formatAmount(loan.paymentWithInsurance) }}
              </div>
            </v-col>
            <v-col cols="6" sm="3">
              <div class="text-caption text-medium-emphasis">Coût total</div>
              <div class="text-h6">{{ formatAmount(loan.totalCost) }}</div>
            </v-col>
            <v-col cols="6" sm="3">
              <div class="text-caption text-medium-emphasis">Remboursé</div>
              <div class="text-h6">{{ loan.paidCount }} / {{ loan.durationMonths }}</div>
            </v-col>
          </v-row>
          <v-progress-linear
            :model-value="repaidPercent(loan)"
            color="primary"
            height="8"
            rounded
            class="mb-2"
          />
          <p
            v-if="contractLine(loan)"
            class="text-body-2 font-weight-medium mb-1"
            data-testid="loan-contract"
          >
            {{ contractLine(loan) }}
          </p>
          <p class="text-body-2 mb-1">{{ loanSummary(loan) }}.</p>
          <p class="text-body-2 text-medium-emphasis mb-1">
            {{ formatAmount(loan.principal) }} à {{ formatRate(loan.annualRate) }}
            <template v-if="loan.effectiveRate !== null && loan.effectiveRate !== undefined">
              (TAEG {{ formatRate(loan.effectiveRate) }})
            </template>
            sur {{ durationLabel(loan.durationMonths) }} · intérêts {{ formatAmount(loan.totalInterest) }} ·
            assurance {{ formatAmount(loan.totalInsurance) }}
            <template v-if="loan.fees > 0"> · frais {{ formatAmount(loan.fees) }}</template>
          </p>
          <p class="text-body-2 text-medium-emphasis mb-4" data-testid="loan-next">
            <template v-if="loan.nextPaymentDate">
              {{ remainingInstallments(loan) }} mensualité(s) restante(s) · prochaine le
              {{ formatDate(loan.nextPaymentDate) }} ({{ formatAmount(loan.nextPaymentAmount ?? 0) }}) · reste
              à payer en intérêts et assurance {{ formatAmount(loan.remainingCost) }}
            </template>
            <template v-else>Crédit remboursé.</template>
            <template v-if="loan.paymentAccountId">
              · prélevé sur {{ loan.paymentAccountName ?? 'un compte non visible' }}
            </template>
          </p>

          <div class="mb-4" data-testid="loan-recurrence">
            <template v-if="loan.recurrenceId">
              <div class="text-body-2">
                Mensualités portées par la récurrence « {{ loan.recurrenceLabel }} ».
              </div>
              <v-alert
                v-if="loan.recurrenceIssues.length"
                type="warning"
                variant="tonal"
                density="compact"
                class="mt-2"
              >
                <div v-for="issue in loan.recurrenceIssues" :key="issue">{{ issue }}</div>
              </v-alert>
            </template>
            <template v-else-if="loan.nextPaymentDate">
              <div class="text-body-2 text-medium-emphasis">
                {{
                  loan.paymentAccountId
                    ? 'Aucune récurrence : les mensualités n’apparaissent pas dans la prévision.'
                    : 'Indiquez le compte de prélèvement pour créer la récurrence des mensualités.'
                }}
              </div>
              <v-btn
                v-if="canCreateRecurrence"
                class="mt-2"
                color="primary"
                variant="tonal"
                size="small"
                :loading="creatingRecurrence"
                data-testid="loan-create-recurrence"
                @click="createRecurrence"
              >
                Créer la récurrence ({{ remainingInstallments(loan) }} virements de
                {{ formatAmount(loan.paymentWithInsurance) }})
              </v-btn>
            </template>
          </div>

          <v-btn-toggle v-model="byYear" mandatory density="compact" variant="outlined" class="mb-2">
            <v-btn :value="false" size="small">Mensualités</v-btn>
            <v-btn :value="true" size="small">Par année</v-btn>
          </v-btn-toggle>
          <v-table v-if="byYear" density="compact" data-testid="loan-years">
            <thead>
              <tr>
                <th>Année</th>
                <th class="text-right">Mensualités</th>
                <th class="text-right">Intérêts</th>
                <th class="text-right">Assurance</th>
                <th class="text-right">Capital</th>
              </tr>
            </thead>
            <tbody>
              <tr v-for="y in years" :key="y.year">
                <td>
                  {{ y.year }} <span class="text-medium-emphasis">({{ y.count }})</span>
                </td>
                <td class="text-right">{{ formatAmount(y.payment) }}</td>
                <td class="text-right">{{ formatAmount(y.interest) }}</td>
                <td class="text-right">{{ formatAmount(y.insurance) }}</td>
                <td class="text-right">{{ formatAmount(y.principal) }}</td>
              </tr>
            </tbody>
          </v-table>
          <template v-else>
            <v-table density="compact" data-testid="loan-schedule">
              <thead>
                <tr>
                  <th>N°</th>
                  <th>Date</th>
                  <th class="text-right">Mensualité</th>
                  <th class="text-right">Intérêts</th>
                  <th class="text-right">Capital</th>
                  <th class="text-right">Restant dû</th>
                </tr>
              </thead>
              <tbody>
                <tr
                  v-for="i in rows"
                  :key="i.number"
                  :class="{
                    'text-medium-emphasis': i.date <= today,
                    'next-installment font-weight-bold': i.number === nextNumber,
                  }"
                >
                  <td>{{ i.number }}</td>
                  <td>{{ formatDate(i.date) }}</td>
                  <td class="text-right">{{ formatAmount(i.payment + i.insurance) }}</td>
                  <td class="text-right">{{ formatAmount(i.interest) }}</td>
                  <td class="text-right">{{ formatAmount(i.principal) }}</td>
                  <td class="text-right">{{ formatAmount(i.remaining) }}</td>
                </tr>
              </tbody>
            </v-table>
            <v-btn variant="text" size="small" class="mt-2" @click="showAll = !showAll">
              {{
                showAll
                  ? 'Autour d’aujourd’hui seulement'
                  : `Tout le tableau (${loan.schedule.length} mensualités)`
              }}
            </v-btn>
          </template>
        </template>

        <v-form v-else-if="editing" v-model="valid" @submit.prevent="save">
          <p class="text-body-2 text-medium-emphasis mb-4">
            Mensualités constantes : le tableau d'amortissement et le capital restant dû en découlent.
          </p>
          <v-row dense>
            <v-col cols="12" sm="6">
              <v-text-field
                v-model="form.principal"
                label="Capital emprunté"
                suffix="€"
                inputmode="decimal"
                :rules="[required, principalRule, amountRule]"
              />
            </v-col>
            <v-col cols="12" sm="6">
              <v-text-field
                v-model="form.rate"
                label="Taux annuel"
                suffix="%"
                inputmode="decimal"
                :rules="[required, rateRule]"
              />
            </v-col>
            <v-col cols="12" sm="6">
              <v-text-field
                v-model="form.months"
                label="Durée"
                suffix="mois"
                inputmode="numeric"
                :rules="[required, monthsRule]"
              />
            </v-col>
            <v-col cols="12" sm="6">
              <v-text-field
                v-model="form.firstPaymentDate"
                label="Première mensualité"
                type="date"
                :rules="[required]"
              />
            </v-col>
            <v-col cols="12" sm="6">
              <v-text-field
                v-model="form.insurance"
                label="Assurance par mois"
                suffix="€"
                inputmode="decimal"
                :rules="[required, amountRule]"
              />
            </v-col>
            <v-col cols="12" sm="6">
              <v-text-field
                v-model="form.effectiveRate"
                label="TAEG (facultatif)"
                suffix="%"
                inputmode="decimal"
                :rules="[optionalRateRule]"
              />
            </v-col>
            <v-col cols="12" sm="6">
              <v-text-field
                v-model="form.fees"
                label="Frais de dossier"
                suffix="€"
                inputmode="decimal"
                :rules="[required, amountRule]"
              />
            </v-col>
          </v-row>
          <div class="text-subtitle-2 mt-2 mb-2">Contrat</div>
          <v-row dense>
            <v-col cols="12" sm="6">
              <v-text-field v-model="form.lender" label="Prêteur" counter="100" maxlength="100" />
            </v-col>
            <v-col cols="12" sm="6">
              <v-text-field
                v-model="form.reference"
                label="Référence du contrat"
                counter="60"
                maxlength="60"
              />
            </v-col>
            <v-col cols="12">
              <v-text-field v-model="form.purpose" label="Objet du crédit" counter="200" maxlength="200" />
            </v-col>
            <v-col cols="12" sm="6">
              <v-select
                v-model="form.paymentAccountId"
                :items="paymentAccounts"
                label="Compte de prélèvement"
                hint="Compte courant d'où partent les mensualités"
                persistent-hint
                clearable
              />
            </v-col>
            <v-col cols="12" sm="6">
              <v-autocomplete
                v-model="form.recurrenceId"
                :items="recurrences"
                label="Récurrence des mensualités"
                hint="Laissez vide pour la créer ensuite depuis le crédit"
                persistent-hint
                clearable
              />
            </v-col>
          </v-row>
          <button type="submit" hidden />
        </v-form>

        <p v-else-if="!loading" class="text-medium-emphasis">Aucune condition de crédit saisie.</p>
      </v-card-text>
      <v-card-actions>
        <template v-if="auth.canWrite && loan && !editing">
          <v-btn
            :color="confirmDelete ? 'error' : undefined"
            :variant="confirmDelete ? 'flat' : 'text'"
            @click="remove"
          >
            {{ confirmDelete ? 'Confirmer la suppression' : 'Supprimer' }}
          </v-btn>
          <v-btn variant="text" @click="editing = true">Modifier</v-btn>
        </template>
        <v-spacer />
        <v-btn v-if="editing && loan" @click="cancelEdit">Annuler</v-btn>
        <v-btn
          v-if="editing"
          color="primary"
          variant="flat"
          :loading="saving"
          :disabled="!valid"
          @click="save"
        >
          Enregistrer
        </v-btn>
        <v-btn @click="visible = false">Fermer</v-btn>
      </v-card-actions>
    </v-card>
  </v-dialog>
</template>

<style scoped>
.next-installment td {
  border-top: 2px solid rgb(var(--v-theme-primary));
}
</style>
