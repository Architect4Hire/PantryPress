import { DOCUMENT } from '@angular/common';
import { inject, Injectable } from '@angular/core';
import type { MediaPhotoChange } from './media-client';

/** A photo's words and focal point as the details panel holds them: empty text is none. */
export interface PhotoFields {
  readonly altText: string;
  readonly caption: string;
  readonly credit: string;
  readonly focalX: number;
  readonly focalY: number;
}

/** A save sent and never answered: sent again exactly - key, version, and change - before anything newer (PP1.9). */
export interface OutstandingPhotoSave {
  readonly key: string;
  readonly change: MediaPhotoChange;
  /** When it was first sent (UTC ISO 8601): the server keeps its key for a day. */
  readonly sentAt: string;
}

/** What the details panel keeps on this device until the server has it (PNFR-007). */
export interface PhotoDraft {
  readonly photoId: string;
  /** The version the edits were made on. */
  readonly baseVersion: string;
  readonly fields: PhotoFields;
  readonly outstanding: OutstandingPhotoSave | null;
}

/** Where drafts sit; every name starts with it, so signing out can forget them all. */
export const PHOTO_DRAFT_PREFIX = 'pp-photo-draft:';

/**
 * A photo's unsaved words, kept in this browser's local storage so a reload, a closed tab, or a lost connection never loses
 * what was typed (PNFR-007, frontend.md "Autosave"), as `PostDrafts` keeps a post's: filed under the signed-in account, the
 * site's slug, and the photo, so another account never meets them and one site's never reaches another's screen. They live
 * only until the server has them, and signing out from the account menu forgets every one. Where storage cannot be used,
 * they are kept for this page only.
 */
@Injectable({ providedIn: 'root' })
export class PhotoDrafts {
  private readonly storage = storageOf(inject(DOCUMENT));
  private readonly memory = new Map<string, string>();
  private cleared = false;

  read(account: string, slug: string, photoId: string): PhotoDraft | null {
    const name = draftName(account, slug, photoId);
    let raw: string | null | undefined;
    try {
      raw = this.storage?.getItem(name);
    } catch {
      raw = undefined;
    }
    raw ??= this.memory.get(name) ?? null;
    if (raw === null) {
      return null;
    }
    try {
      const draft = readDraft(JSON.parse(raw));
      return draft?.photoId === photoId ? draft : null;
    } catch {
      return null;
    }
  }

  write(account: string, slug: string, draft: PhotoDraft): void {
    if (this.cleared) {
      return;
    }
    const name = draftName(account, slug, draft.photoId);
    const raw = JSON.stringify(draft);
    this.memory.set(name, raw);
    try {
      this.storage?.setItem(name, raw);
    } catch {
      // Kept for this page only: a full or refused storage must never stop the typing.
    }
  }

  remove(account: string, slug: string, photoId: string): void {
    const name = draftName(account, slug, photoId);
    this.memory.delete(name);
    try {
      this.storage?.removeItem(name);
    } catch {
      // Nothing was kept there.
    }
  }

  /** Forgets every photo draft on this device, for every account: signing out. */
  clearAll(): void {
    this.cleared = true;
    this.memory.clear();
    try {
      const storage = this.storage;
      if (storage === null) {
        return;
      }
      const names: string[] = [];
      for (let i = 0; i < storage.length; i += 1) {
        const name = storage.key(i);
        if (name?.startsWith(PHOTO_DRAFT_PREFIX)) {
          names.push(name);
        }
      }
      names.forEach((name) => storage.removeItem(name));
    } catch {
      // Nothing could be kept there.
    }
  }
}

function draftName(account: string, slug: string, photoId: string): string {
  return `${PHOTO_DRAFT_PREFIX}${encodeURIComponent(account)}:${encodeURIComponent(slug)}:${encodeURIComponent(photoId)}`;
}

const isRecord = (value: unknown): value is Record<string, unknown> =>
  typeof value === 'object' && value !== null && !Array.isArray(value);
const isText = (value: unknown): value is string => typeof value === 'string';
const isFocal = (value: unknown): value is number =>
  typeof value === 'number' && Number.isInteger(value) && value >= 0 && value <= 1000;

function readFields(value: unknown): PhotoFields | null {
  return isRecord(value) &&
    isText(value['altText']) &&
    isText(value['caption']) &&
    isText(value['credit']) &&
    isFocal(value['focalX']) &&
    isFocal(value['focalY'])
    ? {
        altText: value['altText'],
        caption: value['caption'],
        credit: value['credit'],
        focalX: value['focalX'],
        focalY: value['focalY'],
      }
    : null;
}

function readDraft(value: unknown): PhotoDraft | null {
  if (!isRecord(value) || !isText(value['photoId']) || !isText(value['baseVersion'])) {
    return null;
  }
  const fields = readFields(value['fields']);
  if (fields === null) {
    return null;
  }
  const outstanding = value['outstanding'];
  let save: OutstandingPhotoSave | null = null;
  if (outstanding !== null && outstanding !== undefined) {
    if (
      !isRecord(outstanding) ||
      !isText(outstanding['key']) ||
      outstanding['key'] === '' ||
      !isRecord(outstanding['change']) ||
      !isText(outstanding['sentAt'])
    ) {
      return null;
    }
    // Sent back exactly as it was sent; the server reads it again, as it reads every save.
    save = {
      key: outstanding['key'],
      change: outstanding['change'] as unknown as MediaPhotoChange,
      sentAt: outstanding['sentAt'],
    };
  }
  return {
    photoId: value['photoId'],
    baseVersion: value['baseVersion'],
    fields,
    outstanding: save,
  };
}

function storageOf(document: Document): Storage | null {
  try {
    return document.defaultView?.localStorage ?? null;
  } catch {
    return null;
  }
}
