export interface Session {
  talker: string;
  name: string;
  count: number;
  lastTs: number;
  kind: string;
  text: string;
  sender: string;
  senderName: string;
  isSelf: boolean;
}

export interface Message {
  uid: string;
  talker: string;
  talkerName: string;
  sender: string;
  senderName: string;
  isSelf: boolean;
  ts: number;
  cursor: string;
  kind: string;
  text: string;
  url: string;
  quoted: string;
  mediaName: string | null;
  mediaStatus: string;
}

export interface Page {
  items: Message[];
  next: string | null;
}

export async function api<T>(path: string, params: Record<string, string> = {}, signal?: AbortSignal): Promise<T> {
  const response = await fetch(`/api/${path}?${new URLSearchParams(params)}`, { signal });
  if (!response.ok) throw new Error(`无法读取聊天归档（HTTP ${response.status}）`);
  return response.json();
}

const labels = new Map(Object.entries({
  image: '图片', video: '视频', voice: '语音', file: '文件', emoji: '表情',
  link: '链接', app: '小程序', card: '名片', quote: '引用', location: '位置', other: '其他消息',
}));

export function kindLabel(kind: string) {
  return labels.get(kind);
}

export function messageText(item: Pick<Message, 'text' | 'sender' | 'talker'>) {
  const header = /^([^\s:：]+)[:：][ \t]*\r?\n/.exec(item.text);
  if (!header || !isGroup(item.talker)) return item.text;
  const id = header[1];
  return id === item.sender || /^wxid_[a-z0-9_]+$/i.test(id)
    ? item.text.slice(header[0].length) : item.text;
}

export function patText(item: Pick<Message, 'kind' | 'text' | 'sender' | 'talker'>) {
  const prefix = '[卡片 type=62]';
  const text = messageText(item).trim();
  if (item.kind !== 'app' || !text.startsWith(prefix)) return null;
  return text.slice(prefix.length).trim() || '拍一拍';
}

export function summary(item: Pick<Message, 'kind' | 'text' | 'sender' | 'talker'>) {
  const label = kindLabel(item.kind);
  return ['image', 'video', 'voice', 'file', 'emoji'].includes(item.kind)
    ? `[${label}]` : messageText(item).trim() || (label ? `[${label}]` : '');
}

export const isGroup = (talker: string) => talker.endsWith('@chatroom');

export function displayName(name: string, identity: string) {
  const value = name.trim();
  if (!value || value.toLowerCase() === identity.trim().toLowerCase() ||
      /^(?:wxid_[a-z0-9_]+|[a-z0-9_-]+@(?:chatroom|openim))$/i.test(value)) return '';
  return value;
}

export function conversationName(name: string, talker: string) {
  return displayName(name, talker) || (isGroup(talker) ? '未命名群聊' : '未命名联系人');
}

export function displayTime(seconds: number, mode: 'full' | 'short' | 'message' = 'full') {
  const date = new Date(seconds * 1000);
  const today = new Date();
  const yesterday = new Date();
  yesterday.setDate(today.getDate() - 1);
  const time = date.toLocaleTimeString('zh-CN', {
    hour: '2-digit', minute: '2-digit', second: mode === 'message' ? '2-digit' : undefined, hourCycle: 'h23',
  });
  const short = mode === 'short';
  if (date.toDateString() === today.toDateString()) return time;
  if (date.toDateString() === yesterday.toDateString()) return short ? '昨天' : `昨天 ${time}`;
  const day = date.getFullYear() === today.getFullYear()
    ? `${date.getMonth() + 1}月${date.getDate()}日`
    : `${date.getFullYear()}/${date.getMonth() + 1}/${date.getDate()}`;
  return short ? day : `${day} ${time}`;
}
