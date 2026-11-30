<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import { api } from '@/api/client'
import { ifMatch } from '@/api/concurrency'
import { ApiError, unwrap } from '@/api/errors'
import { useReferenceStore, type Account } from '@/stores/reference'
import { cardDays } from '@/utils/cards'
import { accountTypes, type AccountType } from '@/utils/labels'
import { parseAmount, todayIso } from '@/utils/format'
import { required } from '@/utils/rules'
import AppearancePicker from './AppearancePicker.vue'

const props = defineProps<{ account: Account | null }>()
const visible = defineModel<boolean>({ required: true })
const emit = defineEmits<{ saved: [] }>()

const reference = useReferenceStore()
// Titulaire d'un compte partagé (K4) : sans titulaire, le compte est joint.
const holders = computed(() => [
  { value: null as string | null, title: 'Aucun (compte joint)' },
  ...[...reference.userNames].map(([value, title]) => ({ value: value as string | null, title })),
])

// Carte à débit différé (A10) : le compte courant qui en supporte le débit mensuel.
const checkingAccounts = computed(() =>
  reference.activeAccounts
    .filter((a) => a.type === 'Checking' && a.id !== props.account?.id)
    .map((a) => ({ value: a.id, title: a.name })),
)
const isCard = computed(() => form.value.type === 'DeferredCard')
const isSavings = computed(() => form.value.type === 'Savings')

const form = ref({
  name: '',
  type: 'Checking' as AccountType,
  initialBalance: '0',
  initialDate: todayIso(),
  icon: null as string | null,
  color: null as string | null,
  includeInForecast: true,
  includeInNetWorth: true,
  overdraftThreshold: '0',
  isArchived: false,
  isPrivate: false,
  isEmergencyFund: false,
  holderId: null as string | null,
  debitAccountId: null as string | null,
  cardCutoffDay: 31 as number | null,
  cardDebitDay: 5 as number | null,
  savingsMinimumBalance: '',
  savingsCeiling: '',
})
const valid = ref(false)
const saving = ref(false)
const error = ref<string | null>(null)

const amountRule = (v: string) => parseAmount(v) !== null || 'Montant invalide (2 décimales au plus).'
// Livret (A12) : montant facultatif et positif ; vide = sans minimum ou sans plafond.
const optionalAmount = (v: string) => (v.trim() === '' ? null : parseAmount(v))
const optionalText = (v: number | null | undefined) => (v == null ? '' : String(v).replace('.', ','))
const optionalAmountRule = (v: string) => {
  if (v.trim() === '') return true
  const amount = parseAmount(v)
  return (amount !== null && amount >= 0) || 'Montant positif invalide (2 décimales au plus).'
}
const ceilingRule = (v: string) => {
  const ceiling = optionalAmount(v)
  const minimum = optionalAmount(form.value.savingsMinimumBalance)
  if (ceiling === 0) return "Laissez vide s'il n'y a pas de plafond."
  return (
    ceiling == null || minimum == null || minimum <= ceiling || 'Le plafond est inférieur au solde minimum.'
  )
}

watch(visible, (open) => {
  if (!open) return
  error.value = null
  const a = props.account
  form.value = a
    ? {
        name: a.name,
        type: a.type,
        initialBalance: String(a.initialBalance).replace('.', ','),
        initialDate: a.initialDate,
        icon: a.icon,
        color: a.color,
        includeInForecast: a.includeInForecast,
        includeInNetWorth: a.includeInNetWorth,
        overdraftThreshold: String(a.overdraftThreshold).replace('.', ','),
        isArchived: a.isArchived,
        isPrivate: a.isPrivate,
        isEmergencyFund: a.isEmergencyFund,
        holderId: a.holderId,
        debitAccountId: a.debitAccountId,
        cardCutoffDay: a.cardCutoffDay ?? 31,
        cardDebitDay: a.cardDebitDay ?? 5,
        savingsMinimumBalance: optionalText(a.savingsMinimumBalance),
        savingsCeiling: optionalText(a.savingsCeiling),
      }
    : {
        name: '',
        type: 'Checking',
        initialBalance: '0',
        initialDate: todayIso(),
        icon: 'wallet',
        color: null,
        includeInForecast: true,
        includeInNetWorth: true,
        overdraftThreshold: '0',
        isArchived: false,
        isPrivate: false,
        isEmergencyFund: false,
        holderId: null,
        debitAccountId: null,
        cardCutoffDay: 31,
        cardDebitDay: 5,
        savingsMinimumBalance: '',
        savingsCeiling: '',
      }
})

// Par défaut, seuls les comptes courants (et leurs cartes à débit différé, pour prévoir sur le solde disponible)
// entrent dans la prévision, et seuls les comptes d'épargne dans l'épargne de précaution.
watch(
  () => form.value.type,
  (type) => {
    if (type === 'DeferredCard' && form.value.debitAccountId == null) {
      form.value.debitAccountId = checkingAccounts.value[0]?.value ?? null
    }
    if (props.account) return
    form.value.includeInForecast = type === 'Checking' || type === 'DeferredCard'
    form.value.isEmergencyFund = type === 'Savings'
    if (type === 'DeferredCard') form.value.icon = 'credit-card'
  },
)

async function save() {
  if (!valid.value) return
  saving.value = true
  error.value = null
  const f = form.value
  const body = {
    name: f.name,
    type: f.type,
    initialBalance: parseAmount(f.initialBalance) ?? 0,
    initialDate: f.initialDate,
    icon: f.icon,
    color: f.color,
    includeInForecast: f.includeInForecast,
    includeInNetWorth: f.includeInNetWorth,
    overdraftThreshold: parseAmount(f.overdraftThreshold) ?? 0,
    isArchived: f.isArchived,
    sortOrder: null,
    isPrivate: f.isPrivate,
    isEmergencyFund: f.isEmergencyFund,
    holderId: f.isPrivate ? null : f.holderId,
    debitAccountId: isCard.value ? f.debitAccountId : null,
    cardCutoffDay: isCard.value ? f.cardCutoffDay : null,
    cardDebitDay: isCard.value ? f.cardDebitDay : null,
    savingsMinimumBalance: isSavings.value ? optionalAmount(f.savingsMinimumBalance) : null,
    savingsCeiling: isSavings.value ? optionalAmount(f.savingsCeiling) : null,
  }
  try {
    if (props.account) {
      await unwrap(
        api.PUT('/api/accounts/{id}', {
          params: { path: { id: props.account.id } },
          headers: ifMatch(props.account.version),
          body,
        }),
      )
    } else {
      await unwrap(api.POST('/api/accounts', { body }))
    }
    emit('saved')
    visible.value = false
  } catch (e) {
    error.value = e instanceof ApiError ? e.message : 'Enregistrement impossible.'
  } finally {
    saving.value = false
  }
}
</script>

<template>
  <v-dialog v-model="visible" max-width="560" scrollable>
    <v-card :title="account ? 'Modifier le compte' : 'Nouveau compte'">
      <v-card-text>
        <v-alert v-if="error" type="error" variant="tonal" class="mb-4" :text="error" />
        <v-form v-model="valid" @submit.prevent="save">
          <v-text-field v-model="form.name" label="Nom" :rules="[required]" maxlength="100" v-autofocus />
          <v-select v-model="form.type" :items="accountTypes" label="Type" />
          <template v-if="isCard">
            <v-select
              v-model="form.debitAccountId"
              :items="checkingAccounts"
              label="Compte débité"
              :rules="[required]"
              hint="Compte courant sur lequel l'encours de la carte est débité chaque mois."
              persistent-hint
              no-data-text="Créez d'abord un compte courant."
              class="mb-2"
            />
            <v-row dense>
              <v-col cols="12" sm="6">
                <v-select
                  v-model="form.cardCutoffDay"
                  :items="cardDays"
                  label="Arrêté du relevé"
                  hint="Dernier jour des achats du cycle."
                  persistent-hint
                />
              </v-col>
              <v-col cols="12" sm="6">
                <v-select
                  v-model="form.cardDebitDay"
                  :items="cardDays"
                  label="Jour du débit"
                  hint="Premier jour de débit qui suit l'arrêté."
                  persistent-hint
                />
              </v-col>
            </v-row>
          </template>
          <v-row dense>
            <v-col cols="12" sm="6">
              <v-text-field
                v-model="form.initialBalance"
                :label="isCard ? 'Encours non débité' : 'Solde initial'"
                suffix="€"
                inputmode="decimal"
                :hint="isCard ? 'Achats non encore débités, en négatif.' : undefined"
                :persistent-hint="isCard"
                :rules="[amountRule]"
              />
            </v-col>
            <v-col cols="12" sm="6">
              <v-text-field v-model="form.initialDate" label="À la date du" type="date" :rules="[required]" />
            </v-col>
          </v-row>
          <v-row v-if="isSavings" dense>
            <v-col cols="12" sm="6">
              <v-text-field
                v-model="form.savingsMinimumBalance"
                label="Solde minimum"
                suffix="€"
                inputmode="decimal"
                hint="Facultatif, ex. 10 € pour un Livret A."
                persistent-hint
                :rules="[optionalAmountRule]"
              />
            </v-col>
            <v-col cols="12" sm="6">
              <v-text-field
                v-model="form.savingsCeiling"
                label="Plafond (hors intérêts)"
                suffix="€"
                inputmode="decimal"
                hint="Facultatif, ex. 22 950 € pour un Livret A."
                persistent-hint
                :rules="[optionalAmountRule, ceilingRule]"
              />
            </v-col>
          </v-row>
          <AppearancePicker v-model:icon="form.icon" v-model:color="form.color" />
          <v-text-field
            v-model="form.overdraftThreshold"
            label="Seuil d'alerte"
            suffix="€"
            inputmode="decimal"
            hint="Alerte quand le solde prévu passe sous ce montant."
            persistent-hint
            :rules="[amountRule]"
            class="mb-2"
          />
          <v-switch
            v-model="form.includeInForecast"
            label="Inclus dans la prévision"
            color="primary"
            hide-details
          />
          <v-switch
            v-model="form.includeInNetWorth"
            label="Inclus dans le patrimoine"
            color="primary"
            hide-details
          />
          <v-switch
            v-model="form.isEmergencyFund"
            label="Épargne de précaution"
            color="primary"
            hint="Compte disponible en cas de coup dur : il entre dans le nombre de mois de dépenses couverts."
            persistent-hint
            class="mb-2"
          />
          <v-switch
            v-model="form.isPrivate"
            label="Compte privé (visible de vous seul)"
            color="primary"
            hint="Ses opérations et son solde sont masqués aux autres membres du foyer, y compris dans les totaux."
            persistent-hint
            class="mb-2"
          />
          <v-select
            v-if="!form.isPrivate"
            v-model="form.holderId"
            :items="holders"
            label="Titulaire"
            hint="Pour la répartition des dépenses communes : le membre qui alimente ce compte."
            persistent-hint
            class="mb-2"
          />
          <v-switch
            v-if="account"
            v-model="form.isArchived"
            label="Archivé (masqué, historique conservé)"
            color="primary"
            hide-details
          />
          <button type="submit" hidden />
        </v-form>
      </v-card-text>
      <v-card-actions>
        <v-spacer />
        <v-btn @click="visible = false">Annuler</v-btn>
        <v-btn color="primary" variant="flat" :loading="saving" :disabled="!valid" @click="save">
          Enregistrer
        </v-btn>
      </v-card-actions>
    </v-card>
  </v-dialog>
</template>
