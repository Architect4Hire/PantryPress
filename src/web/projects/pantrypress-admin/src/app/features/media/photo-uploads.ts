import { computed, DestroyRef, inject, Injectable, signal } from '@angular/core';
import type { PpUploadItem } from '@pantrypress/ui';
import { UPLOAD_CANCELLED_CODE } from '../../core/api/api-client';
import type { ApiProblem, ApiResult } from '../../core/api/api-problem';
import { MediaClient, type MediaUploaded } from '../../core/media/media-client';

/**
 * How many photos are sent at once (PP6.9): the server's own allowance for one account (`PhotoUploadsAtOncePerAccount`, 2),
 * so the screen never asks for a refusal it could have waited out.
 */
export const UPLOADS_AT_ONCE = 2;

/** How long to wait before sending again after the server said it was busy without saying how long (seconds). */
export const BUSY_WAIT_SECONDS = 5;

interface Upload {
  readonly id: string;
  readonly file: File;
  readonly status: 'waiting' | 'uploading' | 'done' | 'failed';
  readonly progress: number;
  readonly error?: string;
  /** Set while it waits for the server to have room again: the server's own wait, never the blogger's doing. */
  readonly busy?: boolean;
}

/** What the screen hears of each upload's end. */
export interface UploadEvents {
  /** A photo was added: the library shows it from now on. */
  readonly added: (photo: MediaUploaded) => void;
  /** The session ended; the screen sends the person to sign in. */
  readonly signedOut: (problem: ApiProblem) => void;
}

/**
 * The photos one screen is sending (PP6.9, MED-001): a queue sent two at a time, each with how far it has got, for
 * `pp-uploader` to draw. A 429 is the server's own limit on uploads at once - this account's, or its own whoever sends
 * them - so the photo goes back to waiting and is sent again after `Retry-After`, never shown as an error the blogger
 * caused. Any other refusal is the server's words, with Try again. Remove stops a photo being sent and drops it; one that
 * was added stays in the library. Nothing is sent twice by itself but after a 429, which the server refused before reading
 * a byte; an upload is not safe to repeat, because each one that lands is another photo.
 */
@Injectable()
export class PhotoUploads {
  private readonly media = inject(MediaClient);
  private readonly queue = signal<readonly Upload[]>([]);
  private readonly stops = new Map<string, AbortController>();
  private readonly timers = new Map<string, ReturnType<typeof setTimeout>>();
  private slug: string | null = null;
  private events: UploadEvents | null = null;
  private next = 0;

  /** The list `pp-uploader` draws. */
  readonly items = computed<readonly PpUploadItem[]>(() =>
    this.queue().map((upload) => ({
      id: upload.id,
      name: upload.file.name,
      status: upload.status,
      ...(upload.status === 'uploading' ? { progress: upload.progress } : {}),
      ...(upload.error === undefined ? {} : { error: upload.error }),
    })),
  );

  /** The bytes still to be added, which the site's storage must still have room for. */
  readonly pendingBytes = computed(() =>
    this.queue()
      .filter((upload) => upload.status === 'waiting' || upload.status === 'uploading')
      .reduce((sum, upload) => sum + upload.file.size, 0),
  );

  /** Whether anything is still being sent or waiting to be. */
  readonly busy = computed(() =>
    this.queue().some((upload) => upload.status === 'waiting' || upload.status === 'uploading'),
  );

  constructor() {
    inject(DestroyRef, { optional: true })?.onDestroy(() => this.stopAll());
  }

  /** Which site the photos go to, and who hears how each ends. Set once by the screen before anything is added. */
  start(slug: string, events: UploadEvents): void {
    if (this.slug !== slug) {
      this.stopAll();
      this.queue.set([]);
    }
    this.slug = slug;
    this.events = events;
  }

  add(files: readonly File[]): void {
    const added = files.map<Upload>((file) => ({
      id: `upload-${++this.next}`,
      file,
      status: 'waiting',
      progress: 0,
    }));
    this.queue.update((queue) => [...queue, ...added]);
    this.pump();
  }

  /** Sends a failed photo again: a new press, so a new upload. */
  retry(id: string): void {
    this.change(id, (upload) =>
      upload.status === 'failed'
        ? { ...upload, status: 'waiting', progress: 0, error: undefined }
        : upload,
    );
    this.pump();
  }

  /** Drops a photo from the list, stopping it if it is being sent or waiting to be. */
  remove(id: string): void {
    this.stops.get(id)?.abort();
    this.stops.delete(id);
    this.clearTimer(id);
    this.queue.update((queue) => queue.filter((upload) => upload.id !== id));
    this.pump();
  }

  /** Drops every photo that has finished, added or not. */
  clearFinished(): void {
    this.queue.update((queue) =>
      queue.filter((upload) => upload.status === 'waiting' || upload.status === 'uploading'),
    );
  }

  private pump(): void {
    const queue = this.queue();
    let sending = queue.filter((upload) => upload.status === 'uploading').length;
    for (const upload of queue) {
      if (sending >= UPLOADS_AT_ONCE) {
        return;
      }
      if (upload.status === 'waiting' && !upload.busy) {
        sending += 1;
        void this.send(upload);
      }
    }
  }

  private async send(upload: Upload): Promise<void> {
    const slug = this.slug;
    if (slug === null) {
      return;
    }
    const stop = new AbortController();
    this.stops.set(upload.id, stop);
    this.change(upload.id, (u) => ({ ...u, status: 'uploading', progress: 0, error: undefined }));

    const result: ApiResult<MediaUploaded> = await this.media.upload(slug, upload.file, {
      signal: stop.signal,
      onProgress: (sent, total) => {
        const progress = total > 0 ? Math.min(99, Math.floor((sent / total) * 100)) : 0;
        this.change(upload.id, (u) => (u.status === 'uploading' ? { ...u, progress } : u));
      },
    });
    this.stops.delete(upload.id);
    if (!this.queue().some((u) => u.id === upload.id)) {
      this.pump();
      return;
    }

    if (result.ok) {
      this.change(upload.id, (u) => ({ ...u, status: 'done', progress: 100 }));
      this.events?.added(result.value);
    } else if (result.problem.code === UPLOAD_CANCELLED_CODE) {
      // Removed while it was being sent: already gone from the list.
    } else if (result.problem.status === 429) {
      this.waitThenSend(upload.id, result.problem.retryAfter ?? BUSY_WAIT_SECONDS);
    } else if (result.problem.status === 401) {
      this.change(upload.id, (u) => ({ ...u, status: 'failed', error: result.problem.title }));
      this.events?.signedOut(result.problem);
    } else {
      this.change(upload.id, (u) => ({ ...u, status: 'failed', error: wordsOf(result.problem) }));
    }
    this.pump();
  }

  /** Back to waiting, held for the server's own wait, then free to be sent like any other. */
  private waitThenSend(id: string, seconds: number): void {
    this.change(id, (u) => ({ ...u, status: 'waiting', progress: 0, busy: true }));
    this.clearTimer(id);
    this.timers.set(
      id,
      setTimeout(
        () => {
          this.timers.delete(id);
          this.change(id, (u) => ({ ...u, busy: false }));
          this.pump();
        },
        Math.max(1, seconds) * 1000,
      ),
    );
  }

  private change(id: string, update: (upload: Upload) => Upload): void {
    this.queue.update((queue) =>
      queue.map((upload) => (upload.id === id ? update(upload) : upload)),
    );
  }

  private clearTimer(id: string): void {
    const timer = this.timers.get(id);
    if (timer !== undefined) {
      clearTimeout(timer);
      this.timers.delete(id);
    }
  }

  private stopAll(): void {
    this.stops.forEach((stop) => stop.abort());
    this.stops.clear();
    this.timers.forEach((timer) => clearTimeout(timer));
    this.timers.clear();
  }
}

/** A refusal in the server's own words: a field's first message for a refused name, else its title. */
function wordsOf(problem: ApiProblem): string {
  const first = problem.errors === undefined ? undefined : Object.values(problem.errors)[0]?.[0];
  return first ?? problem.title;
}
