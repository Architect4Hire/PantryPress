import { DOCUMENT } from '@angular/common';
import { inject, Injectable } from '@angular/core';
import type { PostContent } from './posts-client';

/**
 * A save that was sent and never answered: sent again exactly - the same key, version, and post - until an answer
 * comes, because it may have landed, and only its replay says so (PP1.9).
 */
export interface OutstandingPostSave {
  readonly key: string;
  /** The version it was sent with; null for the save that creates the post. */
  readonly version: string | null;
  readonly content: PostContent;
  /** When it was first sent (UTC ISO 8601): the server remembers its key for 24 hours (PP1.9). */
  readonly sentAt: string;
}

/**
 * What the post editor keeps on this device until the server has it (PNFR-007, POST-003): the form as typed, which of
 * its fields were edited since the version it was made on, and any save still waiting for an answer. Its shape is the
 * editor's; this store only keeps it, and reads back an object or nothing.
 */
export interface PostDraft {
  /** The post's id; null for a new post the server has not made yet. */
  readonly postId: string | null;
  /** The version the edits were made on; null for a new post. */
  readonly baseVersion: string | null;
  readonly fields: Readonly<Record<string, unknown>>;
  readonly edited: readonly string[];
  readonly outstanding: OutstandingPostSave | null;
}

/** Where drafts sit; every name starts with it, so signing out can forget them all. */
export const POST_DRAFT_PREFIX = 'pp-post-draft:';

/**
 * Unsaved post edits, kept in this browser's local storage so a reload, a closed tab, or a lost connection never loses
 * what was typed (PNFR-007). Filed under the signed-in account, the site's slug, and the post (or `new`), as
 * `RecipeDrafts` files a recipe's, so another account never meets them and one site's draft never reaches another's
 * screen. They hold the blogger's own words, so they live only until the server has them, and signing out from the
 * account menu forgets every one. Where storage cannot be used, drafts are kept for this page only.
 */
@Injectable({ providedIn: 'root' })
export class PostDrafts {
  private readonly storage = storageOf(inject(DOCUMENT));
  private readonly memory = new Map<string, string>();
  private cleared = false;

  read(account: string, slug: string, postId: string | null): PostDraft | null {
    const name = draftName(account, slug, postId);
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
      return readDraft(JSON.parse(raw));
    } catch {
      return null;
    }
  }

  write(account: string, slug: string, postId: string | null, draft: PostDraft): void {
    if (this.cleared) {
      return;
    }
    const name = draftName(account, slug, postId);
    const raw = JSON.stringify(draft);
    this.memory.set(name, raw);
    try {
      this.storage?.setItem(name, raw);
    } catch {
      // Kept for this page only: a full or refused storage must never stop the typing.
    }
  }

  remove(account: string, slug: string, postId: string | null): void {
    const name = draftName(account, slug, postId);
    this.memory.delete(name);
    try {
      this.storage?.removeItem(name);
    } catch {
      // Nothing was kept there.
    }
  }

  /** Forgets every post draft on this device, for every account: signing out. */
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
        if (name?.startsWith(POST_DRAFT_PREFIX)) {
          names.push(name);
        }
      }
      names.forEach((name) => storage.removeItem(name));
    } catch {
      // Nothing could be kept there.
    }
  }
}

function draftName(account: string, slug: string, postId: string | null): string {
  return `${POST_DRAFT_PREFIX}${encodeURIComponent(account)}:${encodeURIComponent(slug)}:${postId ?? 'new'}`;
}

const isRecord = (value: unknown): value is Record<string, unknown> =>
  typeof value === 'object' && value !== null && !Array.isArray(value);
const isText = (value: unknown): value is string => typeof value === 'string';
const isTextOrNull = (value: unknown): value is string | null => value === null || isText(value);

function readDraft(value: unknown): PostDraft | null {
  if (
    !isRecord(value) ||
    !isTextOrNull(value['postId']) ||
    !isTextOrNull(value['baseVersion']) ||
    !isRecord(value['fields']) ||
    !Array.isArray(value['edited']) ||
    !(value['edited'] as unknown[]).every(isText)
  ) {
    return null;
  }
  const outstanding = value['outstanding'];
  let save: OutstandingPostSave | null = null;
  if (outstanding !== null && outstanding !== undefined) {
    if (
      !isRecord(outstanding) ||
      !isText(outstanding['key']) ||
      outstanding['key'] === '' ||
      !isTextOrNull(outstanding['version']) ||
      !isRecord(outstanding['content']) ||
      !isText(outstanding['sentAt'])
    ) {
      return null;
    }
    save = {
      key: outstanding['key'],
      version: outstanding['version'],
      // Sent back exactly as it was sent; the server reads it again, as it reads every save.
      content: outstanding['content'] as unknown as PostContent,
      sentAt: outstanding['sentAt'],
    };
  }
  return {
    postId: value['postId'],
    baseVersion: value['baseVersion'],
    fields: value['fields'],
    edited: value['edited'] as string[],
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
