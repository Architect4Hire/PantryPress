import { TestBed } from '@angular/core/testing';
import type { ApiResult } from '../../core/api/api-problem';
import { UPLOAD_CANCELLED_CODE } from '../../core/api/api-client';
import { MediaClient, type MediaPhoto, type MediaUploaded } from '../../core/media/media-client';
import { PHOTO_DRAFT_PREFIX, PhotoDrafts } from '../../core/media/photo-drafts';
import { pinCrop } from './focal-point';
import { checkPhotos, TOO_MANY_PIXELS } from './photo-checks';
import { PhotoUploads } from './photo-uploads';
import {
  bytesInWords,
  CHECKING_GIVES_UP_AFTER_MS,
  photoState,
  PREPARING_GIVES_UP_AFTER_MS,
  storageInWords,
} from './photo-words';

const NOW = Date.parse('2026-12-07T12:00:00Z');

function photo(extra: Partial<MediaPhoto>): MediaPhoto {
  return {
    id: '0b1c2d3e-4f5a-4b6c-8d7e-9f0a1b2c3d4e',
    fileName: 'pie.jpg',
    type: 'jpeg',
    sizeBytes: 1,
    status: 'ready',
    createdAt: new Date(NOW - 60_000).toISOString(),
    problem: null,
    width: 10,
    height: 10,
    altText: null,
    caption: null,
    credit: null,
    focalX: 500,
    focalY: 500,
    uploaderId: null,
    updatedAt: new Date(NOW).toISOString(),
    version: '1',
    ...extra,
  };
}

const ago = (ms: number) => new Date(NOW - ms).toISOString();

describe("a photo's standing in words (PP6.9)", () => {
  it('waits while it is checked or prepared, then stops waiting', () => {
    expect(photoState(photo({ status: 'staged' }), NOW)).toMatchObject({
      label: 'Checking',
      waiting: true,
      usable: false,
    });
    expect(photoState(photo({ status: 'accepted' }), NOW)).toMatchObject({
      label: 'Preparing',
      waiting: true,
    });
    expect(
      photoState(photo({ status: 'staged', createdAt: ago(CHECKING_GIVES_UP_AFTER_MS + 1) }), NOW),
    ).toMatchObject({ stage: 'not-checked', waiting: false, uploadAgain: true });
    expect(
      photoState(
        photo({ status: 'accepted', createdAt: ago(PREPARING_GIVES_UP_AFTER_MS + 1) }),
        NOW,
      ),
    ).toMatchObject({ stage: 'not-prepared', uploadAgain: true });
    // Ready a moment before its picture exists; later, a picture that would not load is a passing failure, looked at
    // again, and never told as a photo to upload again - only the server's not-prepared says that.
    expect(photoState(photo({}), NOW, true)).toMatchObject({
      label: 'Preparing',
      waiting: true,
      usable: true,
    });
    expect(
      photoState(photo({ createdAt: ago(PREPARING_GIVES_UP_AFTER_MS + 1) }), NOW, true),
    ).toMatchObject({
      stage: 'picture-missing',
      label: 'Ready',
      uploadAgain: false,
      waiting: true,
      usable: true,
    });
    expect(photoState(photo({}), NOW)).toMatchObject({
      label: 'Ready',
      usable: true,
      message: null,
    });
  });

  it("says each refusal plainly, and never names malware or a limit but a photo's size", () => {
    const words = (problem: MediaPhoto['problem'], status: MediaPhoto['status'] = 'rejected') =>
      photoState(photo({ status, problem }), NOW).message;
    expect(words('unsafe')).toBe("This file isn't safe to use.");
    expect(words('not-checked')).toContain("We couldn't check this photo.");
    expect(words('unreadable')).toContain("We couldn't open this photo.");
    expect(words('too-large')).toBe('This photo is too large to use. Upload a smaller one.');
    expect(words('not-prepared', 'ready')).toContain("We couldn't prepare this photo.");
    expect(words(null)).toContain("This photo can't be used.");
    for (const problem of [
      'unsafe',
      'not-checked',
      'unreadable',
      'too-large',
      'not-prepared',
      null,
    ] as const) {
      expect(words(problem)).not.toMatch(/malware|virus|byte|megapixel|limit/i);
    }
  });

  it('says sizes and storage in the same words everywhere', () => {
    const GiB = 1024 ** 3;
    expect(bytesInWords(0)).toBe('0 KB');
    expect(bytesInWords(500)).toBe('1 KB');
    expect(bytesInWords(1.5 * 1024 ** 2)).toBe('1.5 MB');
    expect(bytesInWords(340 * 1024 ** 2)).toBe('340 MB');
    expect(storageInWords({ usedBytes: Math.round(1.2 * GiB), limitBytes: 2 * GiB })).toBe(
      '1.2 GB of 2 GB used',
    );
    // Used space rounds down, so storage with room left never reads as full; no unit is ever shown as 1024 of itself.
    expect(storageInWords({ usedBytes: Math.round(1.96 * GiB), limitBytes: 2 * GiB })).toBe(
      '1.9 GB of 2 GB used',
    );
    expect(bytesInWords(1023.6 * 1024 ** 2)).toBe('1 GB');
    expect(bytesInWords(1023.6 * 1024 ** 2, 'down')).toBe('1023 MB');
  });
});

describe('the checks made before a photo is sent (PP6.9)', () => {
  const file = (name: string, size: number, type = 'image/jpeg') => {
    const made = new File(['x'], name, { type });
    Object.defineProperty(made, 'size', { value: size });
    return made;
  };

  it('takes photos in order while they fit, and names the rest', async () => {
    const checks = await checkPhotos(
      [file('a.jpg', 4), file('b.jpg', 4), file('c.jpg', 1)],
      6,
      () => Promise.resolve(null),
    );
    expect(checks.accepted.map((f) => f.name)).toEqual(['a.jpg', 'c.jpg']);
    expect(checks.refused).toEqual([
      { name: 'b.jpg', reason: "it won't fit: your photo storage has 1 KB left." },
    ]);
    expect(checks.full).toBe(true);

    const none = await checkPhotos([file('a.jpg', 4)], 0, () => Promise.resolve(null));
    expect(none.refused[0].reason).toBe("it won't fit: your photo storage is full.");
    // When the storage could not be read, the server decides.
    expect(
      (await checkPhotos([file('a.jpg', 4)], null, () => Promise.resolve(null))).accepted.length,
    ).toBe(1);
  });

  it("refuses too many pixels where the browser can tell, and leaves a HEIC's to the server", async () => {
    const asked: string[] = [];
    const checks = await checkPhotos(
      [
        file('wide.png', 1, 'image/png'),
        file('long.webp', 1, 'image/webp'),
        file('pie.heic', 1, 'image/heic'),
        file('ok.jpg', 1),
      ],
      null,
      (f) => {
        asked.push(f.name);
        return Promise.resolve(
          f.name === 'wide.png'
            ? { width: 8000, height: 7000 }
            : f.name === 'long.webp'
              ? { width: 20_001, height: 10 }
              : { width: 10, height: 10 },
        );
      },
    );
    expect(asked).toEqual(['wide.png', 'long.webp', 'ok.jpg']);
    expect(checks.refused).toEqual([
      { name: 'wide.png', reason: TOO_MANY_PIXELS },
      { name: 'long.webp', reason: TOO_MANY_PIXELS },
    ]);
    expect(checks.accepted.map((f) => f.name)).toEqual(['pie.heic', 'ok.jpg']);
  });
});

describe('the photos being sent (PP6.9)', () => {
  type Answer = (value: ApiResult<MediaUploaded>) => void;

  function setup() {
    const pending: { name: string; answer: Answer; signal?: AbortSignal }[] = [];
    const media = {
      upload: (_slug: string, file: File, options: { signal?: AbortSignal } = {}) =>
        new Promise<ApiResult<MediaUploaded>>((resolve) => {
          pending.push({ name: file.name, answer: resolve, signal: options.signal });
          options.signal?.addEventListener('abort', () =>
            resolve({
              ok: false,
              problem: { status: 0, code: UPLOAD_CANCELLED_CODE, title: 'Stopped.' },
            }),
          );
        }),
    };
    TestBed.configureTestingModule({
      providers: [PhotoUploads, { provide: MediaClient, useValue: media }],
    });
    const uploads = TestBed.inject(PhotoUploads);
    const added: string[] = [];
    uploads.start('apple-pie', {
      added: (p) => added.push(p.fileName),
      signedOut: () => undefined,
    });
    return { uploads, pending, added };
  }

  const done = (name: string): ApiResult<MediaUploaded> => ({
    ok: true,
    status: 201,
    value: {
      id: 'x',
      fileName: name,
      type: 'jpeg',
      sizeBytes: 1,
      status: 'staged',
      createdAt: '2026-12-07T12:00:00Z',
    },
  });
  const tick = () => new Promise((resolve) => setTimeout(resolve));

  it('sends two at a time, the next as one finishes, and says how each ended', async () => {
    const { uploads, pending, added } = setup();
    uploads.add(['a', 'b', 'c'].map((n) => new File(['x'], `${n}.jpg`)));
    expect(pending.map((p) => p.name)).toEqual(['a.jpg', 'b.jpg']);
    expect(uploads.items().map((i) => i.status)).toEqual(['uploading', 'uploading', 'waiting']);

    pending[0].answer(done('a.jpg'));
    await tick();
    expect(pending.map((p) => p.name)).toEqual(['a.jpg', 'b.jpg', 'c.jpg']);
    pending[1].answer({
      ok: false,
      problem: {
        status: 415,
        code: 'photo-type-unsupported',
        title: "That file isn't a photo we can use.",
      },
    });
    await tick();

    expect(added).toEqual(['a.jpg']);
    expect(uploads.items().map((i) => [i.status, i.error])).toEqual([
      ['done', undefined],
      ['failed', "That file isn't a photo we can use."],
      ['uploading', undefined],
    ]);
    expect(uploads.pendingBytes()).toBe(1);
  });

  it('stops and drops a photo being sent when it is removed', async () => {
    const { uploads, pending } = setup();
    uploads.add([new File(['x'], 'a.jpg')]);
    const id = uploads.items()[0].id;
    uploads.remove(id);
    await tick();
    expect(pending[0].signal?.aborted).toBe(true);
    expect(uploads.items()).toEqual([]);
  });
});

describe("a photo's drafts (PP6.9)", () => {
  afterEach(() => localStorage.clear());

  it('are filed by account, site, and photo, and all forgotten on signing out', () => {
    const drafts = TestBed.inject(PhotoDrafts);
    const draft = {
      photoId: 'p1',
      baseVersion: '3',
      fields: { altText: 'Mine', caption: '', credit: '', focalX: 1, focalY: 2 },
      outstanding: null,
    };
    drafts.write('me', 'apple-pie', draft);
    expect(drafts.read('me', 'apple-pie', 'p1')).toEqual(draft);
    expect(drafts.read('me', 'plum-tart', 'p1')).toBeNull();
    expect(drafts.read('you', 'apple-pie', 'p1')).toBeNull();
    localStorage.setItem(`${PHOTO_DRAFT_PREFIX}me:apple-pie:p2`, '{"photoId":"p2"}');
    expect(drafts.read('me', 'apple-pie', 'p2')).toBeNull();

    drafts.clearAll();
    expect(Object.keys(localStorage).filter((k) => k.startsWith(PHOTO_DRAFT_PREFIX))).toEqual([]);
  });
});

// The crop drawn over the subject is the crop the server makes (MediaDerivativesTests' cases): the largest 2:3 region,
// around the point, pushed back inside the photo.
describe("the Pinterest crop drawn over a photo's subject (PP6.9)", () => {
  it('is the largest two-by-three region holding the point, as the server makes it', () => {
    expect(pinCrop(4000, 3000, 500, 500)).toMatchObject({ width: 2000, height: 3000 });
    expect(pinCrop(1200, 3000, 500, 500)).toMatchObject({ width: 1200, height: 1800 });
    expect(pinCrop(1000, 1500, 500, 500)).toEqual({ left: 0, top: 0, width: 1000, height: 1500 });
    expect(pinCrop(900, 600, 500, 500)).toMatchObject({ width: 400, height: 600 });
    expect([0, 250, 500, 750, 1000].map((x) => pinCrop(3000, 1000, x, 500).left)).toEqual([
      0, 417, 1167, 1917, 2334,
    ]);
  });
});
