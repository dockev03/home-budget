<script setup lang="ts">
import { computed, nextTick } from 'vue'
import { mdiDeleteOutline, mdiPlus } from '@mdi/js'
import { formatAmount } from '@/utils/format'
import { categoryKindTitle, type CategoryKind } from '@/utils/labels'
import {
  emptyAllocationLine,
  remainingAmount,
  suggestedAmount,
  type AllocationLine,
} from '@/utils/allocation'

/**
 * Ventilation sur plusieurs catégories (B5, E11) : lignes catégorie / montant / note (et tags si fournis),
 * avec le reste à répartir par rapport au total. Une ligne ajoutée, ou une ligne vide qui prend le focus,
 * reçoit le reste ; le formulaire n'est valide que lorsque tout est réparti.
 */
const props = defineProps<{
  /** Montant total saisi, dans le sens de l'opération. */
  total: string
  categoryItems: { value: string; title: string; kind: CategoryKind }[]
  /** Tags proposés ; sans cette liste, les lignes n'ont pas de tags. */
  tagItems?: string[]
  amountRule: (v: string) => true | string
}>()
const lines = defineModel<AllocationLine[]>({ required: true })

const remaining = computed(() => remainingAmount(props.total, lines.value))

const remainingRule = () =>
  remaining.value === null ||
  remaining.value === 0 ||
  (remaining.value > 0
    ? `Reste ${formatAmount(remaining.value)} à répartir.`
    : `La ventilation dépasse le total de ${formatAmount(-remaining.value)}.`)

function addLine() {
  lines.value.push({ ...emptyAllocationLine(), amount: suggestedAmount(props.total, lines.value) })
}

/**
 * Une ligne vide reçoit le reste dès qu'on y entre ; le montant proposé est sélectionné, pour qu'une saisie
 * le remplace au lieu de s'y ajouter.
 */
async function fillEmpty(line: AllocationLine, event: FocusEvent) {
  if (line.amount.trim()) return
  const suggested = suggestedAmount(props.total, lines.value)
  if (!suggested) return
  line.amount = suggested
  await nextTick()
  const input = event.target
  if (input instanceof HTMLInputElement && document.activeElement === input) input.select()
}
</script>

<template>
  <v-card variant="outlined" class="mb-4 pa-2" data-testid="split-lines">
    <div class="text-subtitle-2 mb-2 px-1">Ventilation</div>
    <v-row v-for="(line, index) in lines" :key="index" dense align="center">
      <v-col cols="12" sm="6">
        <v-autocomplete
          v-model="line.categoryId"
          :items="categoryItems"
          :label="`Catégorie ${index + 1}`"
          density="compact"
          hide-details="auto"
          clearable
        >
          <template #item="{ props: itemProps, item }">
            <v-list-item v-bind="itemProps" :subtitle="categoryKindTitle(item.kind)" />
          </template>
        </v-autocomplete>
      </v-col>
      <v-col cols="5" sm="3">
        <v-text-field
          v-model="line.amount"
          label="Montant"
          suffix="€"
          inputmode="decimal"
          density="compact"
          hide-details="auto"
          :rules="[amountRule]"
          :data-testid="`split-amount-${index}`"
          @focus="fillEmpty(line, $event)"
        />
      </v-col>
      <v-col cols="5" sm="2">
        <v-text-field v-model="line.memo" label="Note" density="compact" hide-details maxlength="200" />
      </v-col>
      <v-col cols="2" sm="1" class="text-right">
        <v-btn
          :icon="mdiDeleteOutline"
          variant="text"
          size="small"
          :disabled="lines.length <= 2"
          :aria-label="`Retirer la ligne ${index + 1}`"
          @click="lines.splice(index, 1)"
        />
      </v-col>
      <v-col v-if="tagItems" cols="12" class="pb-3">
        <v-combobox
          v-model="line.tags"
          :items="tagItems"
          :label="`Tags ${index + 1}`"
          density="compact"
          hide-details
          multiple
          chips
          closable-chips
          :delimiters="[',']"
        />
      </v-col>
    </v-row>
    <div class="d-flex flex-wrap align-center mt-2">
      <v-btn :prepend-icon="mdiPlus" variant="text" size="small" @click="addLine">Ajouter une ligne</v-btn>
      <v-spacer />
      <v-input
        :model-value="remaining"
        :rules="[remainingRule]"
        hide-details="auto"
        class="flex-grow-0 px-2"
        data-testid="split-remaining"
      >
        <span v-if="remaining === 0" class="text-body-2 text-success">Tout est réparti</span>
        <span v-else-if="remaining !== null && remaining > 0" class="text-body-2">
          Reste à répartir : <strong>{{ formatAmount(remaining) }}</strong>
        </span>
      </v-input>
    </div>
  </v-card>
</template>
