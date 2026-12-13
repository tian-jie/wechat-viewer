<script setup lang="ts">
import { computed, nextTick, onMounted, ref } from 'vue';
import { Alert, Button, Dialog, Input, Loading } from 'tdesign-vue-next';
import {
  AddCircleIcon, AppIcon, CallIcon, ChatBubbleIcon, ChatDoubleFilledIcon, ChevronDownIcon,
  ChevronLeftIcon, CloseIcon, CutIcon, ExploreIcon, FolderIcon, MenuIcon, MicrophoneIcon, MobileIcon, MoreIcon,
  SearchIcon, SmileIcon, SoundIcon, UserAddIcon,
} from 'tdesign-icons-vue-next';
import ChatAvatar from './ChatAvatar.vue';
import MessageBody from './MessageBody.vue';
import { api, conversationName, displayName, displayTime, isGroup, messageText, patText, summary } from './archive';
import type { Message, Page, Session } from './archive';

const sessions = ref<Session[]>([]);
const selected = ref<Session>();
const thread = ref<Message[]>([]);
const older = ref<string | null>(null);
const anchor = ref<Message>();
const searchText = ref('');
const activeQuery = ref('');
const searchResults = ref<Message[]>([]);
const searchNext = ref<string | null>(null);
const loadingSessions = ref(true);
const loadingThread = ref(false);
const loadingOlder = ref(false);
const loadingSearch = ref(false);
const sessionError = ref('');
const threadError = ref('');
const searchError = ref('');
const stream = ref<HTMLElement>();
const searchField = ref<{ focus: () => void }>();
const compactThread = ref(false);
const details = ref(false);
const preview = ref('');
let threadRequest: AbortController | undefined;
let searchRequest: AbortController | undefined;
let lastScrollTop = 0;

const filteredSessions = computed(() => {
  const query = searchText.value.trim().toLocaleLowerCase();
  return query ? sessions.value.filter(s => conversationName(s.name, s.talker).toLocaleLowerCase().includes(query)) : sessions.value;
});
const sessionMap = computed(() => new Map(sessions.value.map(s => [s.talker, s])));
const selectedName = computed(() => selected.value ? conversationName(selected.value.name, selected.value.talker) : '');
const timeline = computed(() => thread.value.map(message => ({ message, pat: patText(message) })));
const lastError = (error: unknown) => error instanceof Error ? error.message : '无法读取聊天归档';

async function loadSessions() {
  loadingSessions.value = true;
  sessionError.value = '';
  try {
    sessions.value = await api<Session[]>('sessions');
    const first = sessions.value[0];
    if (first) void openThread(first, undefined, false);
  } catch (error) {
    sessionError.value = lastError(error);
  } finally {
    loadingSessions.value = false;
  }
}

async function openThread(session: Session, matched?: Message, reveal = true) {
  threadRequest?.abort();
  const request = threadRequest = new AbortController();
  selected.value = session;
  anchor.value = matched;
  compactThread.value = reveal;
  thread.value = [];
  older.value = null;
  loadingOlder.value = false;
  lastScrollTop = 0;
  threadError.value = '';
  loadingThread.value = true;
  try {
    const params: Record<string, string> = { talker: session.talker };
    if (matched) params.through = matched.cursor;
    const page = await api<Page>('messages', params, request.signal);
    if (request.signal.aborted) return;
    thread.value = page.items;
    older.value = page.next;
  } catch (error) {
    if (!request.signal.aborted) threadError.value = lastError(error);
  } finally {
    if (!request.signal.aborted) {
      loadingThread.value = false;
      await nextTick();
      if (!request.signal.aborted && stream.value) {
        stream.value.scrollTop = stream.value.scrollHeight;
        lastScrollTop = stream.value.scrollTop;
        fillShortThread(stream.value);
      }
    }
  }
}

async function loadOlder() {
  const request = threadRequest;
  const pane = stream.value;
  if (!request || !pane || !older.value || !selected.value || loadingOlder.value) return;
  loadingOlder.value = true;
  threadError.value = '';
  try {
    const page = await api<Page>('messages', { talker: selected.value.talker, before: older.value }, request.signal);
    if (request.signal.aborted) return;
    const previousHeight = pane.scrollHeight;
    const previousTop = pane.scrollTop;
    thread.value = [...page.items, ...thread.value];
    older.value = page.next;
    await nextTick();
    if (!request.signal.aborted) {
      pane.scrollTop = previousTop + pane.scrollHeight - previousHeight;
      lastScrollTop = pane.scrollTop;
    }
  } catch (error) {
    if (!request.signal.aborted) threadError.value = lastError(error);
  } finally {
    if (!request.signal.aborted) {
      loadingOlder.value = false;
      fillShortThread(pane);
    }
  }
}

function fillShortThread(pane: HTMLElement) {
  if (!threadError.value && pane.clientHeight > 0 && pane.scrollHeight <= pane.clientHeight)
    void loadOlder();
}

function onThreadScroll(event: Event) {
  if (!(event.currentTarget instanceof HTMLElement)) return;
  const top = Math.max(0, event.currentTarget.scrollTop);
  const towardOlder = top < lastScrollTop;
  lastScrollTop = top;
  if (towardOlder && top <= 64 && !threadError.value) void loadOlder();
}

function clearSearch() {
  searchRequest?.abort();
  activeQuery.value = '';
  searchResults.value = [];
  searchNext.value = null;
  loadingSearch.value = false;
  searchError.value = '';
}

async function search(more = false) {
  const query = more ? activeQuery.value : searchText.value.trim();
  if (!query || (more && (!searchNext.value || loadingSearch.value))) return;
  searchRequest?.abort();
  const request = searchRequest = new AbortController();
  const params: Record<string, string> = { q: query };
  if (more && searchNext.value) params.before = searchNext.value;
  if (!more) {
    activeQuery.value = query;
    searchResults.value = [];
    searchNext.value = null;
  }
  loadingSearch.value = true;
  searchError.value = '';
  try {
    const page = await api<Page>('search', params, request.signal);
    if (request.signal.aborted) return;
    searchResults.value = more ? [...searchResults.value, ...page.items] : page.items;
    searchNext.value = page.next;
  } catch (error) {
    if (!request.signal.aborted) searchError.value = lastError(error);
  } finally {
    if (!request.signal.aborted) loadingSearch.value = false;
  }
}

function openResult(message: Message) {
  const session = sessionMap.value.get(message.talker);
  if (session) void openThread(session, message);
  else searchError.value = '这条消息所属的会话不在归档列表中。';
}

function latest() {
  if (selected.value) void openThread(selected.value);
}

function retryThread() {
  if (thread.value.length) void loadOlder();
  else if (selected.value) void openThread(selected.value, anchor.value);
}

function sessionPreview(session: Session) {
  const pat = patText(session);
  if (pat) return pat;
  const preview = summary(session);
  if (!preview) return '暂无消息';
  const sender = session.isSelf ? '我' : displayName(session.senderName, session.sender);
  return isGroup(session.talker) && sender && session.kind !== 'system' ? `${sender}：${preview}` : preview;
}

function senderLabel(message: Message) {
  return message.isSelf ? '我' : displayName(message.senderName, message.sender) ||
    (isGroup(message.talker) ? '群成员' : selectedName.value);
}

onMounted(loadSessions);
</script>

<template>
  <div class="wechat-window" :class="{ 'compact-thread': compactThread }">
    <nav class="rail" aria-label="侧边工具栏">
      <div class="window-lights" aria-hidden="true"><i></i><i></i><i></i></div>
      <div class="profile-avatar" title="本机归档"><ChatAvatar name="我" identity="local" /></div>
      <button type="button" class="rail-button current" aria-label="会话" @click="compactThread = false; searchText = ''; clearSearch()"><ChatDoubleFilledIcon /></button>
      <span class="rail-button" title="归档不包含实时通讯录"><UserAddIcon /></span>
      <span class="rail-button" title="只读归档"><AppIcon /></span>
      <span class="rail-button" title="只读归档"><ExploreIcon /></span>
      <div class="rail-spacer"></div>
      <span class="rail-button" title="本机归档"><MobileIcon /></span>
      <button type="button" class="rail-button" aria-label="关于归档" @click="details = true"><MenuIcon /></button>
    </nav>

    <aside class="inbox" aria-label="会话列表">
      <form class="searchbar" @submit.prevent="search()">
        <Input ref="searchField" v-model="searchText" size="small" placeholder="搜索" aria-label="搜索会话或消息" clearable
          :maxlength="100" @change="clearSearch">
          <template #prefix-icon><SearchIcon /></template>
        </Input>
        <button type="button" class="icon-button search-action" :title="searchText.trim() ? '全文搜索' : '搜索聊天记录'"
          aria-label="全文搜索" @click="searchText.trim() ? search() : searchField?.focus()">
          <SearchIcon v-if="searchText.trim()" /><AddCircleIcon v-else />
        </button>
      </form>
      <div class="inbox-list">
        <div v-if="loadingSessions" class="minor-status"><Loading text="正在读取…" /></div>
        <div v-else-if="sessionError" class="minor-status">{{ sessionError }}<br /><Button size="small" variant="text" @click="loadSessions">重试</Button></div>
        <template v-else>
          <div v-if="searchText.trim() && !activeQuery" class="search-hint">按回车搜索全部聊天记录</div>
          <div v-if="activeQuery" class="result-list">
            <div class="search-hint">聊天记录 · {{ activeQuery }}</div>
            <button v-for="item in searchResults" :key="item.uid" type="button" class="session-row"
              :class="{ active: item.uid === anchor?.uid }" @click="openResult(item)">
              <ChatAvatar :name="conversationName(item.talkerName, item.talker)" :identity="item.talker" :group="isGroup(item.talker)" />
              <span class="session-content"><span class="session-top"><span class="session-name">{{ conversationName(item.talkerName, item.talker) }}</span>
                <time>{{ displayTime(item.ts, 'short') }}</time></span><span class="session-preview">{{ patText(item) ?? (messageText(item).trim() || summary(item)) }}</span></span>
            </button>
            <div v-if="loadingSearch" class="minor-status"><Loading text="正在搜索…" /></div>
            <div v-else-if="searchError" class="minor-status">{{ searchError }}<br /><Button size="small" variant="text" @click="search(!!searchNext)">重试</Button></div>
            <div v-else-if="!searchResults.length" class="minor-status">没有匹配的消息</div>
            <Button v-else-if="searchNext" class="list-more" size="small" variant="text" @click="search(true)">更多结果</Button>
          </div>
          <template v-else>
            <button v-for="session in filteredSessions" :key="session.talker" type="button" class="session-row"
              :class="{ active: session.talker === selected?.talker }" :aria-current="session.talker === selected?.talker"
              @click="openThread(session)">
              <ChatAvatar :name="conversationName(session.name, session.talker)" :identity="session.talker" :group="isGroup(session.talker)" />
              <span class="session-content"><span class="session-top"><span class="session-name">{{ conversationName(session.name, session.talker) }}</span>
                <time>{{ displayTime(session.lastTs, 'short') }}</time></span><span class="session-preview">{{ sessionPreview(session) }}</span></span>
            </button>
            <div v-if="!filteredSessions.length" class="minor-status">{{ searchText.trim() ? '没有匹配的会话' : '归档中没有会话' }}</div>
          </template>
        </template>
      </div>
    </aside>

    <main class="chat-pane" aria-label="聊天记录">
      <template v-if="selected">
        <header class="chat-header">
          <button type="button" class="icon-button back-button" aria-label="返回会话" @click="compactThread = false"><ChevronLeftIcon /></button>
          <h1 :title="selectedName">{{ selectedName }}</h1>
          <button type="button" class="icon-button" title="搜索聊天记录" aria-label="搜索聊天记录" @click="compactThread = false; nextTick(() => searchField?.focus())"><ChatBubbleIcon /><ChevronDownIcon class="small-chevron" /></button>
          <span class="icon-button unavailable" title="归档不支持通话"><CallIcon /></span>
          <button type="button" class="icon-button" aria-label="会话详情" title="会话详情" @click="details = true"><MoreIcon /></button>
        </header>
        <div v-if="anchor" class="anchor-bar">查看搜索结果 <Button size="small" variant="text" @click="latest">返回最新消息</Button></div>
        <section ref="stream" class="stream" aria-label="消息列表" tabindex="0" @scroll.passive="onThreadScroll">
          <div v-if="loadingOlder" class="loading-older" role="status"><Loading text="正在加载更早消息…" /></div>
          <div v-if="loadingThread" class="minor-status"><Loading text="正在读取…" /></div>
          <Alert v-else-if="threadError" theme="error" :message="threadError">
            <template #operation><Button size="small" variant="text" @click="retryThread">重试</Button></template>
          </Alert>
          <div v-else-if="!thread.length" class="minor-status">没有消息</div>
          <article v-for="{ message, pat } in timeline" :key="message.uid" class="message-row"
            :class="{ self: message.isSelf, highlighted: message.uid === anchor?.uid }">
            <div v-if="pat" class="system-message pat-notice"><span>{{ pat }}</span></div>
            <div v-else-if="message.kind === 'system'" class="system-message">{{ messageText(message) }}</div>
            <div v-else class="message-main">
              <ChatAvatar :name="senderLabel(message)" :identity="message.isSelf ? 'local' : (message.sender || message.talker)" />
              <div class="message-column">
                <div v-if="!message.isSelf && isGroup(message.talker)" class="sender-name">{{ senderLabel(message) }}</div>
                <MessageBody :message="message" @preview="preview = $event" />
              </div>
            </div>
            <time class="message-time" :datetime="new Date(message.ts * 1000).toISOString()">{{ displayTime(message.ts, 'message') }}</time>
          </article>
        </section>
        <footer class="composer" aria-label="只读归档，不支持发送消息">
          <div class="composer-tools" aria-hidden="true"><SmileIcon /><AppIcon /><FolderIcon /><CutIcon /><MicrophoneIcon /></div>
          <div class="composer-send"><SoundIcon aria-hidden="true" /><Button theme="default" size="small" disabled>发送</Button></div>
        </footer>
      </template>
      <div v-else class="no-selection"><ChatDoubleFilledIcon /><span>微信聊天归档</span></div>
    </main>

    <Dialog v-model:visible="details" :header="selectedName || '微信聊天归档'" :footer="false">
      <p v-if="selected">已归档 {{ selected.count.toLocaleString('zh-CN') }} 条消息。</p>
      <p>本机只读浏览，不连接微信，也不发送消息。</p>
    </Dialog>
    <Dialog :visible="!!preview" :header="false" :footer="false" :close-btn="false" placement="center"
      width="96dvw" dialog-class-name="image-preview-dialog" @close="preview = ''">
      <img v-if="preview" class="image-preview" :src="preview" alt="原始消息图片" />
      <button type="button" class="image-preview-close" aria-label="关闭图片预览" @click="preview = ''"><CloseIcon /></button>
    </Dialog>
  </div>
</template>
