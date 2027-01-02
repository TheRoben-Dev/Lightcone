// Storage access (admins): what the server may really do in each place it uses, and the files in them.
import { get, post } from './api';

export interface Step { text: string; cmd?: string | null }
export interface Place {
  path: string; /** Libraries and other things that use it; empty for a share or disk nothing uses. */ uses: string[];
  kind: 'smb' | 'nfs' | 'network' | 'disk'; source?: string | null; /** Its name when Lightcone connected it. */ share?: string | null;
  free?: number | null; read: boolean; write: boolean;
  state: 'ok' | 'readonly' | 'partly' | 'blocked' | 'full' | 'slow' | 'offline' | 'risky'; title: string; text: string;
  steps: Step[]; guides: { name: string; steps: Step[] }[]; fix?: { do: string; label: string; ask: string } | null;
}
export interface Access { at?: string | null; /** False when the helper on the server is missing or too old. */ helper: boolean; places: Place[] }
export interface FileRow { name: string; path: string; kind: 'folder' | 'file' | 'link'; size?: number | null; changed?: string | null; read?: boolean | null; write?: boolean | null }
export interface Folder { path: string; parent?: string | null; free?: number | null; read?: boolean | null; write?: boolean | null; /** How many more there are than are listed. */ more: number; items: FileRow[] }
export interface Weight { path: string; folder: boolean; files: number; folders: number; size: number; names: string[]; warn?: string | null }

export const storage = {
  last: () => get<Access>('/api/admin/storage'),
  check: () => post<Access>('/api/admin/storage/check'),
  fix: (path: string, what: string) => post<Access>('/api/admin/storage/fix', { path, do: what }),
  files: (path: string) => get<Folder>(`/api/admin/storage/files?path=${encodeURIComponent(path)}`),
  try: (path: string) => post<{ state: Place['state']; title: string; text: string }>('/api/admin/storage/try', { path }),
  weigh: (path: string) => get<Weight>(`/api/admin/storage/weigh?path=${encodeURIComponent(path)}`),
  remove: (path: string, password: string, w: Weight) => post('/api/admin/storage/delete', { path, password, files: w.files, size: w.size }),
};
export const filesAt = (path: string) => `/settings/files${path ? `?in=${encodeURIComponent(path)}` : ''}`;
