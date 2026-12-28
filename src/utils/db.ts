import type { MediaRecordFull, MediaRecordMeta, StorageSummary } from '../types';

const DB_NAME = 'sr-master-studio-db';
const DB_VERSION = 1;
const STORE_NAME = 'media';

function openDB(): Promise<IDBDatabase> {
  return new Promise((resolve, reject) => {
    if (typeof indexedDB === 'undefined') {
      reject(new Error('IndexedDB is unavailable in this browser context.'));
      return;
    }
    const request = indexedDB.open(DB_NAME, DB_VERSION);
    request.onupgradeneeded = () => {
      const db = request.result;
      if (!db.objectStoreNames.contains(STORE_NAME)) {
        const store = db.createObjectStore(STORE_NAME, { keyPath: 'id' });
        store.createIndex('createdAt', 'createdAt', { unique: false });
        store.createIndex('kind', 'kind', { unique: false });
      }
    };
    request.onsuccess = () => resolve(request.result);
    request.onerror = () => reject(request.error || new Error('Failed to open local media storage.'));
  });
}

export async function saveMediaRecord(record: MediaRecordFull): Promise<void> {
  const db = await openDB();
  return new Promise((resolve, reject) => {
    const tx = db.transaction(STORE_NAME, 'readwrite');
    const store = tx.objectStore(STORE_NAME);
    store.put(record);
    tx.oncomplete = () => {
      db.close();
      resolve();
    };
    tx.onerror = () => {
      db.close();
      reject(tx.error || new Error('Failed to save media record locally.'));
    };
  });
}

export async function listMediaMeta(): Promise<MediaRecordMeta[]> {
  const db = await openDB();
  return new Promise((resolve, reject) => {
    const tx = db.transaction(STORE_NAME, 'readonly');
    const store = tx.objectStore(STORE_NAME);
    const items: MediaRecordMeta[] = [];
    const req = store.openCursor();
    req.onsuccess = () => {
      const cursor = req.result;
      if (cursor) {
        const val = cursor.value as MediaRecordFull;
        const { blob: _omitBlob, ...meta } = val;
        items.push(meta);
        cursor.continue();
      } else {
        db.close();
        items.sort((a, b) => b.createdAt - a.createdAt);
        resolve(items);
      }
    };
    req.onerror = () => {
      db.close();
      reject(req.error || new Error('Failed to read local library.'));
    };
  });
}

export async function getMediaRecord(id: string): Promise<MediaRecordFull | null> {
  const db = await openDB();
  return new Promise((resolve, reject) => {
    const tx = db.transaction(STORE_NAME, 'readonly');
    const req = tx.objectStore(STORE_NAME).get(id);
    req.onsuccess = () => {
      db.close();
      resolve((req.result as MediaRecordFull) || null);
    };
    req.onerror = () => {
      db.close();
      reject(req.error || new Error('Failed to load media file.'));
    };
  });
}

export async function renameMediaRecord(id: string, newName: string): Promise<void> {
  const record = await getMediaRecord(id);
  if (!record) throw new Error('Recording not found.');
  record.name = newName;
  await saveMediaRecord(record);
}

export async function deleteMediaRecord(id: string): Promise<void> {
  const db = await openDB();
  return new Promise((resolve, reject) => {
    const tx = db.transaction(STORE_NAME, 'readwrite');
    tx.objectStore(STORE_NAME).delete(id);
    tx.oncomplete = () => {
      db.close();
      resolve();
    };
    tx.onerror = () => {
      db.close();
      reject(tx.error || new Error('Failed to delete media file.'));
    };
  });
}

export async function cleanupOldMedia(maxAgeDays: number): Promise<number> {
  if (!Number.isFinite(maxAgeDays) || maxAgeDays <= 0) return 0;
  const cutoff = Date.now() - maxAgeDays * 86_400_000;
  const db = await openDB();
  return new Promise((resolve, reject) => {
    const tx = db.transaction(STORE_NAME, 'readwrite');
    const store = tx.objectStore(STORE_NAME);
    let deleted = 0;
    const req = store.openCursor();
    req.onsuccess = () => {
      const cursor = req.result;
      if (cursor) {
        const val = cursor.value as MediaRecordFull;
        if (val.createdAt && val.createdAt < cutoff) {
          cursor.delete();
          deleted += 1;
        }
        cursor.continue();
      }
    };
    tx.oncomplete = () => {
      db.close();
      resolve(deleted);
    };
    tx.onerror = () => {
      db.close();
      reject(tx.error || new Error('Failed to clean up old media.'));
    };
  });
}

export async function getStorageSummary(items?: MediaRecordMeta[]): Promise<StorageSummary> {
  const records = items ?? (await listMediaMeta());
  let libraryBytes = 0;
  let videoCount = 0;
  let audioCount = 0;
  let screenshotCount = 0;
  for (const r of records) {
    libraryBytes += r.size || 0;
    if (r.kind === 'video') videoCount += 1;
    else if (r.kind === 'audio') audioCount += 1;
    else screenshotCount += 1;
  }

  let usedBytes = libraryBytes;
  let quotaBytes = 0;
  if (navigator.storage && typeof navigator.storage.estimate === 'function') {
    try {
      const est = await navigator.storage.estimate();
      usedBytes = est.usage ?? libraryBytes;
      quotaBytes = est.quota ?? 0;
    } catch {
      // Fallback to libraryBytes
    }
  }

  return { usedBytes, quotaBytes, libraryBytes, videoCount, audioCount, screenshotCount };
}
