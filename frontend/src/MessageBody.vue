<script setup lang="ts">
import { computed, ref } from 'vue';
import { FileIcon, ImageErrorIcon } from 'tdesign-icons-vue-next';
import { kindLabel, messageText } from './archive';
import type { Message } from './archive';

const props = defineProps<{ message: Message }>();
const emit = defineEmits<{ preview: [url: string] }>();
const failed = ref(false);
const media = computed(() => props.message.mediaName ? `/api/media/${encodeURIComponent(props.message.mediaName)}` : '');
const extension = computed(() => props.message.mediaName?.split('.').at(-1)?.toLowerCase() ?? '');
const image = computed(() => /^(jpg|jpeg|png|gif|webp|bmp)$/.test(extension.value));
const video = computed(() => /^(mp4|mov|webm)$/.test(extension.value));
const audio = computed(() => /^(mp3|m4a|wav|ogg|aac)$/.test(extension.value));
const label = computed(() => kindLabel(props.message.kind));
const text = computed(() => {
  const value = messageText(props.message).trim();
  return label.value && value === `[${label.value}]` ? '' : value;
});
const external = computed(() => /^https?:\/\//i.test(props.message.url) ? props.message.url : '');
const parts = computed(() => text.value.split(/(https?:\/\/[^\s<>"']+)/gi));
</script>

<template>
  <div class="message-content">
    <button v-if="media && image && !failed" class="photo media-frame" type="button" title="查看大图" @click="emit('preview', media)">
      <img :src="media" alt="图片消息" @error="failed = true" />
    </button>
    <video v-else-if="media && video && !failed" class="media-frame" :src="media" controls preload="metadata" @error="failed = true" />
    <audio v-else-if="media && audio && !failed" :src="media" controls preload="none" @error="failed = true" />
    <a v-else-if="media && !failed" class="file-card" :href="media" download>
      <FileIcon /><span>{{ text || message.mediaName }}<small>{{ image || video ? '下载媒体' : '下载归档文件' }}</small></span>
    </a>
    <div v-else-if="failed || message.mediaStatus === 'skipped' || ['image', 'video', 'voice', 'file'].includes(message.kind)" class="bubble missing-media">
      <ImageErrorIcon />
      <span>{{ label }} · {{ message.mediaStatus === 'skipped' ? '超出导出体积上限' : '媒体不可用' }}</span>
      <a v-if="media" :href="media" download>尝试下载</a>
    </div>
    <div v-if="(text && (!media || image || video || audio)) || external || message.quoted || (!text && !media && !['image', 'video', 'voice', 'file'].includes(message.kind))" class="bubble">
      <span v-if="text" class="message-text"><template v-for="(part, index) in parts" :key="index"><a v-if="index % 2" :href="part" target="_blank" rel="noopener noreferrer">{{ part }}</a><template v-else>{{ part }}</template></template></span>
      <a v-if="external && !text.includes(external)" class="message-link" :href="external" target="_blank" rel="noopener noreferrer">{{ external }}</a>
      <span v-if="!text && !external && !message.quoted">[{{ label || '空消息' }}]</span>
      <blockquote v-if="message.quoted">{{ message.quoted }}</blockquote>
    </div>
  </div>
</template>
