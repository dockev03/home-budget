<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import {
  mdiBankOutline,
  mdiBankTransfer,
  mdiChartLine,
  mdiCreditCardClockOutline,
  mdiLockOutline,
  mdiPencil,
  mdiPercentOutline,
  mdiPlus,
  mdiShieldCheckOutline,
} from '@mdi/js'
import { ApiError } from '@/api/errors'
import AccountBankDialog from '@/components/AccountBankDialog.vue'
import AccountDialog from '@/components/AccountDialog.vue'
import CardStatementsDialog from '@/components/CardStatementsDialog.vue'
import LoanDialog from '@/components/LoanDialog.vue'
import SavingsInterestDialog from '@/components/SavingsInterestDialog.vue'
import ValuationsDialog from '@/components/ValuationsDialog.vue'
import { useAuthStore } from '@/stores/auth'
import { useReferenceStore, type Account } from '@/stores/reference'
import { formatAmount } from '@/utils/format'
import { iconPath } from '@/utils/icons'
import { availableText, nextDebitText } from '@/utils/cards'
import { accountLogoUrl, bankSummary } from '@/utils/bank'
import { accountTypes } from '@/utils/labels'
import { ceilingGauge, isBelowMinimum, savingsSummary } from '@/utils/savings'

const reference = useReferenceStore()
const auth = useAuthStore()
const showArchived = ref(false)
const dialog = ref(false)
const editing = ref<Account | null>(null)
const valuationsDialog = ref(false)
const valued = ref<Account | null>(null)
const loanDialog = ref(false)
const loanAccount = ref<Account | null>(null)
const savingsDialog = ref(false)
const savingsAccount = ref<Account | null>(null)
const cardDialog = ref(false)
const cardAccount = ref<Account | null>(null)
const bankDialog = ref(false)
const bankAccount = ref<Account | null>(null)
const error = ref<string | null>(null)

const accountName = (id: string | null) => (id ? reference.accountById.get(id)?.name : undefined)

const groups = computed(() =>
  accountTypes
    .map((type) => ({
      ...type,
      accounts: reference.accounts.filter(
        (a) => a.type === type.value && (showArchived.value || !a.isArchived),
      ),
    }))
    .filter((g) => g.accounts.length > 0),
)

function edit(account: Account | null) {
  editing.value = account
  dialog.value = true
}

function openValuations(account: Account) {
  valued.value = account
  valuationsDialog.value = true
}

function openLoan(account: Account) {
  loanAccount.value = account
  loanDialog.value = true
}

function openCard(account: Account) {
  cardAccount.value = account
  cardDialog.value = true
}

function openBank(account: Account) {
  bankAccount.value = account
  bankDialog.value = true
}

function openSavings(account: Account) {
  savingsAccount.value = account
  savingsDialog.value = true
}

async function reload() {
  try {
    await reference.loadAccounts()
  } catch (e) {
    error.value = e instanceof ApiError ? e.message : 'Chargement impossible.'
  }
}

onMounted(() => reference.load(true).catch(() => (error.value = 'Chargement impossible.')))
</script>

<template>
  <div class="d-flex align-center mb-4">
    <h1 class="text-h5 font-weight-bold">Comptes</h1>
    <v-spacer />
    <v-btn v-if="auth.canWrite" color="primary" :prepend-icon="mdiPlus" @click="edit(null)"
      >Nouveau compte</v-btn
    >
  </div>

  <v-alert v-if="error" type="error" variant="tonal" class="mb-4" :text="error" />

  <v-card class="mb-4" color="primary" variant="tonal">
    <v-card-text class="d-flex align-center">
      <span class="text-subtitle-1">Patrimoine net</span>
      <v-spacer />
      <span class="text-h6 font-weight-bold" data-testid="net-worth">{{
        formatAmount(reference.netWorth)
      }}</span>
    </v-card-text>
  </v-card>

  <v-alert
    v-if="reference.accounts.length === 0"
    type="info"
    variant="tonal"
    text="Créez votre premier compte : son solde initial à une date sert de point de départ."
  />

  <v-card v-for="group in groups" :key="group.value" class="mb-4">
    <v-card-subtitle class="pt-3">{{ group.title }}</v-card-subtitle>
    <v-list lines="one">
      <v-list-item
        v-for="account in group.accounts"
        :key="account.id"
        :to="{ name: 'transactions', query: { accountId: account.id } }"
        :class="{ 'text-disabled': account.isArchived }"
      >
        <template #prepend>
          <v-avatar v-if="account.logoUpdatedAt" rounded="lg" class="account-logo" data-testid="account-logo">
            <v-img
              :src="accountLogoUrl(account.id, account.logoUpdatedAt)!"
              :alt="`Logo de ${account.name}`"
            />
          </v-avatar>
          <v-avatar v-else :color="account.color ?? 'primary'" variant="tonal">
            <v-icon :icon="iconPath(account.icon ?? group.icon)" />
          </v-avatar>
        </template>
        <v-list-item-title>
          {{ account.name }}
          <v-icon
            v-if="account.isPrivate"
            :icon="mdiLockOutline"
            size="small"
            class="ml-1"
            title="Compte privé"
          />
          <v-icon
            v-if="account.isEmergencyFund"
            :icon="mdiShieldCheckOutline"
            size="small"
            class="ml-1"
            title="Épargne de précaution"
          />
          <v-chip v-if="account.isArchived" size="x-small" class="ml-2">Archivé</v-chip>
          <v-chip
            v-if="isBelowMinimum(account)"
            size="x-small"
            color="error"
            class="ml-2"
            data-testid="below-minimum"
            :title="`Solde minimum : ${formatAmount(account.savingsMinimumBalance ?? 0)}`"
          >
            Sous le minimum
          </v-chip>
        </v-list-item-title>
        <v-list-item-subtitle
          v-if="bankSummary(account.bankName, account.ibanLast4)"
          data-testid="bank-summary"
        >
          {{ bankSummary(account.bankName, account.ibanLast4) }}
        </v-list-item-subtitle>
        <v-list-item-subtitle v-if="account.remainingPrincipal != null">
          Capital restant dû : {{ formatAmount(account.remainingPrincipal) }}
        </v-list-item-subtitle>
        <v-list-item-subtitle v-if="savingsSummary(account)" data-testid="savings-summary">
          {{ savingsSummary(account) }}
        </v-list-item-subtitle>
        <div v-if="ceilingGauge(account)" class="mt-1" data-testid="ceiling-gauge">
          <v-progress-linear
            :model-value="ceilingGauge(account)!.percent"
            :color="ceilingGauge(account)!.color"
            height="6"
            rounded
            :aria-label="`Remplissage du plafond de ${account.name}`"
          />
          <div class="text-caption text-medium-emphasis">{{ ceilingGauge(account)!.text }}</div>
        </div>
        <v-list-item-subtitle v-if="availableText(account)" data-testid="available-balance">
          {{ availableText(account) }}
        </v-list-item-subtitle>
        <v-list-item-subtitle v-if="nextDebitText(account)" data-testid="next-debit">
          {{ nextDebitText(account, accountName(account.debitAccountId)) }}
        </v-list-item-subtitle>
        <v-list-item-subtitle v-if="account.futureBalance !== account.balance">
          Avec les opérations à venir : {{ formatAmount(account.futureBalance) }}
        </v-list-item-subtitle>
        <template #append>
          <span class="font-weight-medium mr-2" :class="account.balance < 0 ? 'text-error' : ''">
            {{ formatAmount(account.balance) }}
          </span>
          <v-btn
            v-if="account.type === 'Investment'"
            :icon="mdiChartLine"
            variant="text"
            size="small"
            :aria-label="`Valorisations de ${account.name}`"
            @click.prevent.stop="openValuations(account)"
          />
          <v-btn
            v-if="account.type === 'Credit'"
            :icon="mdiBankTransfer"
            variant="text"
            size="small"
            :aria-label="`Crédit ${account.name}`"
            @click.prevent.stop="openLoan(account)"
          />
          <v-btn
            v-if="account.type === 'Savings'"
            :icon="mdiPercentOutline"
            variant="text"
            size="small"
            :aria-label="`Rémunération de ${account.name}`"
            @click.prevent.stop="openSavings(account)"
          />
          <v-btn
            v-if="account.type === 'DeferredCard'"
            :icon="mdiCreditCardClockOutline"
            variant="text"
            size="small"
            :aria-label="`Relevés de ${account.name}`"
            @click.prevent.stop="openCard(account)"
          />
          <v-btn
            :icon="mdiBankOutline"
            variant="text"
            size="small"
            :aria-label="`Banque de ${account.name}`"
            @click.prevent.stop="openBank(account)"
          />
          <v-btn
            v-if="auth.canWrite"
            :icon="mdiPencil"
            variant="text"
            size="small"
            :aria-label="`Modifier ${account.name}`"
            @click.prevent.stop="edit(account)"
          />
        </template>
      </v-list-item>
    </v-list>
  </v-card>

  <v-switch v-model="showArchived" label="Afficher les comptes archivés" color="primary" hide-details />

  <AccountDialog v-model="dialog" :account="editing" @saved="reload" />
  <ValuationsDialog v-model="valuationsDialog" :account="valued" @changed="reload" />
  <LoanDialog v-model="loanDialog" :account="loanAccount" @changed="reload" />
  <SavingsInterestDialog v-model="savingsDialog" :account="savingsAccount" @changed="reload" />
  <CardStatementsDialog v-model="cardDialog" :account="cardAccount" />
  <AccountBankDialog
    v-model="bankDialog"
    :account="bankAccount"
    :can-write="auth.canWrite"
    @changed="reload"
  />
</template>

<style scoped>
/* Logo de la banque : affiché entier sur fond neutre, quelle que soit sa forme. */
.account-logo {
  background: rgb(var(--v-theme-surface-light));
}
.account-logo :deep(.v-img__img) {
  object-fit: contain;
  padding: 2px;
}
</style>
