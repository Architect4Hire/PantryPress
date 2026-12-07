import type { PpTone } from '@pantrypress/ui';
import type { MediaPhoto, MediaStorageUsage } from '../../core/media/media-client';

/**
 * How long a photo may stay being checked before the screen stops waiting for it (PP6.3's hand-off; DECIDE default). The
 * server gives up on a scan an hour after upload and refuses the photo, so past this something else went wrong - the
 * store never answered, or the check died on its last try - and the photo stays staged for good.
 */
export const CHECKING_GIVES_UP_AFTER_MS = 75 * 60 * 1000;

/**
 * How long a photo may stay being prepared - accepted, or ready with nothing made from it yet - before the screen stops
 * waiting for it (PP6.4 and PP6.5's hand-offs; DECIDE default). Preparing takes seconds; past this it will not finish.
 */
export const PREPARING_GIVES_UP_AFTER_MS = 15 * 60 * 1000;

/** Where a photo stands, in the blogger's terms rather than the server's. */
export type PhotoStage =
  | 'checking'
  | 'preparing'
  | 'ready'
  | 'not-checked'
  | 'not-prepared'
  | 'unsafe'
  | 'unreadable'
  | 'too-large'
  | 'refused'
  | 'picture-missing';

export interface PhotoState {
  readonly stage: PhotoStage;
  /** The pill's words beside the photo. */
  readonly label: string;
  readonly tone: PpTone | 'neutral';
  /** What happened, in a sentence, when there is something to say. */
  readonly message: string | null;
  /** Whether uploading it again (or another) is the way on. */
  readonly uploadAgain: boolean;
  /** Whether the photo may still change by itself, so the screen looks again. */
  readonly waiting: boolean;
  /** Whether a post may use it. */
  readonly usable: boolean;
}

const UPLOAD_AGAIN = 'Upload it again, or choose another photo.';

/**
 * A photo's standing in words (PP6.9). The server's `problem` decides wherever it is set; a photo stuck being checked or
 * prepared has none, so how long it has waited decides instead. `pictureMissing` is a ready photo whose picture could not
 * be had: for a moment after it is ready that is its files still being made (PP6.5's hand-off); later it may be a passing
 * failure, so it is never told to the blogger as a photo to upload again - only the server's `not-prepared` says that.
 * Malware is never named beyond "isn't safe to use", and nothing says anything about bytes or limits but a photo too
 * large to use.
 */
export function photoState(photo: MediaPhoto, now: number, pictureMissing = false): PhotoState {
  const age = now - Date.parse(photo.createdAt);
  switch (photo.problem) {
    case 'unsafe':
      return refused('unsafe', "This file isn't safe to use.");
    case 'not-checked':
      return refused('not-checked', `We couldn't check this photo. ${UPLOAD_AGAIN}`, 'Not checked');
    case 'unreadable':
      return refused('unreadable', `We couldn't open this photo. ${UPLOAD_AGAIN}`);
    case 'too-large':
      return refused('too-large', 'This photo is too large to use. Upload a smaller one.');
    case 'not-prepared':
      return notPrepared();
    default:
      break;
  }
  switch (photo.status) {
    case 'rejected':
      return refused('refused', `This photo can't be used. ${UPLOAD_AGAIN}`);
    case 'staged':
      return age > CHECKING_GIVES_UP_AFTER_MS
        ? refused('not-checked', `We couldn't check this photo. ${UPLOAD_AGAIN}`, 'Not checked')
        : waiting('checking', 'Checking', "We're checking this photo. It'll be ready in a moment.");
    case 'accepted':
      return age > PREPARING_GIVES_UP_AFTER_MS
        ? notPrepared()
        : waiting(
            'preparing',
            'Preparing',
            "We're preparing this photo. It'll be ready in a moment.",
          );
    case 'ready':
      if (pictureMissing) {
        return age > PREPARING_GIVES_UP_AFTER_MS
          ? {
              stage: 'picture-missing',
              label: 'Ready',
              tone: 'neutral',
              message: "Its picture couldn't be shown just now. We'll try again in a moment.",
              uploadAgain: false,
              waiting: true,
              usable: true,
            }
          : {
              ...waiting(
                'preparing',
                'Preparing',
                "We're preparing this photo. It'll be ready in a moment.",
              ),
              usable: true,
            };
      }
      return {
        stage: 'ready',
        label: 'Ready',
        tone: 'success',
        message: null,
        uploadAgain: false,
        waiting: false,
        usable: true,
      };
  }
}

function refused(stage: PhotoStage, message: string, label = "Can't be used"): PhotoState {
  return {
    stage,
    label,
    tone: 'danger',
    message,
    uploadAgain: true,
    waiting: false,
    usable: false,
  };
}

function notPrepared(): PhotoState {
  return {
    stage: 'not-prepared',
    label: "Couldn't be prepared",
    tone: 'warning',
    message: `We couldn't prepare this photo. ${UPLOAD_AGAIN}`,
    uploadAgain: true,
    waiting: false,
    usable: false,
  };
}

function waiting(stage: PhotoStage, label: string, message: string): PhotoState {
  return { stage, label, tone: 'info', message, uploadAgain: false, waiting: true, usable: false };
}

/**
 * A size in the blogger's words, the same everywhere it is shown: "1.2 GB", "340 MB", "85 KB". Counted in 1,024s, as the
 * server's limits are, so 2 GiB of storage reads "2 GB". One decimal below ten, none above, never a trailing ".0", and the
 * unit chosen after rounding, so nothing reads "1024 MB". `down` rounds down, for space used: storage that still has room
 * never reads as full.
 */
export function bytesInWords(bytes: number, round: 'nearest' | 'down' = 'nearest'): string {
  const units = ['KB', 'MB', 'GB', 'TB'];
  const step = (value: number): number => {
    const scale = value < 10 ? 10 : 1;
    return (round === 'down' ? Math.floor(value * scale) : Math.round(value * scale)) / scale;
  };
  let value = bytes / 1024;
  let unit = 0;
  while (unit < units.length - 1 && step(value) >= 1024) {
    value /= 1024;
    unit += 1;
  }
  const shown = unit === 0 && bytes > 0 ? Math.max(1, step(value)) : step(value);
  return `${shown} ${units[unit]}`;
}

/** "1.2 GB of 2 GB used", never naming a plan (PP6.8's hand-off); what is used is rounded down. */
export function storageInWords(usage: MediaStorageUsage): string {
  return `${bytesInWords(usage.usedBytes, 'down')} of ${bytesInWords(usage.limitBytes)} used`;
}

/** How much more the site may keep; none once it is at or past its limit. */
export function roomLeft(usage: MediaStorageUsage): number {
  return Math.max(0, usage.limitBytes - usage.usedBytes);
}

/** A photo's size as it is seen, "4032 × 3024", once it is known. */
export function dimensions(photo: Pick<MediaPhoto, 'width' | 'height'>): string | null {
  return photo.width === null || photo.height === null ? null : `${photo.width} × ${photo.height}`;
}

/** What the photo's file was, as the blogger would call it. */
export function typeInWords(type: MediaPhoto['type']): string {
  return { jpeg: 'JPEG', png: 'PNG', webp: 'WebP', heic: 'HEIC' }[type];
}
