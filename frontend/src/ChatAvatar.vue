<script setup lang="ts">
import { computed } from 'vue';
import { UsergroupIcon } from 'tdesign-icons-vue-next';

const props = defineProps<{ name: string; identity: string; group?: boolean }>();
const colors = ['#54827d', '#727db1', '#976c78', '#5483ac', '#8c765c', '#537e99', '#6b8e67'];
const tint = computed(() => colors[
  Array.from(props.identity).reduce((hash, char) => (hash * 31 + char.charCodeAt(0)) >>> 0, 0) % colors.length
]);
const initial = computed(() => Array.from(props.name.trim())[0]?.toUpperCase() || '·');
</script>

<template>
  <span class="chat-avatar" :class="{ 'group-avatar': group }" :style="{ '--avatar-tint': tint }" aria-hidden="true">
    <UsergroupIcon v-if="group" />
    <template v-else>{{ initial }}</template>
  </span>
</template>
