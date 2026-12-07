import { TestBed } from '@angular/core/testing';
import { ApiClient } from '../api/api-client';
import { ApiResult, readProblem } from '../api/api-problem';
import { MediaClient, readPhoto, usesOf } from './media-client';
import { MEDIA_LIBRARY } from './media-library';

const PHOTO = {
  id: '0b1c2d3e-4f5a-4b6c-8d7e-9f0a1b2c3d4e',
  fileName: 'pie.jpg',
  type: 'jpeg',
  sizeBytes: 3_145_728,
  status: 'ready',
  createdAt: '2026-12-07T12:00:00Z',
  problem: null,
  width: 4032,
  height: 3024,
  altText: 'A pie cooling',
  caption: null,
  credit: null,
  focalX: 333,
  focalY: 667,
  uploaderId: null,
  updatedAt: '2026-12-07T12:05:00.123Z',
  version: '4',
};

class FakeApi {
  readonly calls: { method: string; path: string; options: unknown }[] = [];
  answer: ApiResult<unknown> = {
    ok: true,
    status: 200,
    value: { items: [PHOTO], nextCursor: null },
  };
  private record(method: string, path: string, options: unknown = {}) {
    this.calls.push({ method, path: String(path), options });
    return Promise.resolve(this.answer);
  }
  get(path: unknown, options?: unknown) {
    return this.record('GET', String(path), options);
  }
  put(path: unknown, options?: unknown) {
    return this.record('PUT', String(path), options);
  }
  delete(path: unknown, options?: unknown) {
    return this.record('DELETE', String(path), options);
  }
  upload(path: unknown, _file: Blob, options?: unknown) {
    return this.record('UPLOAD', String(path), options);
  }
}

function setup() {
  const api = new FakeApi();
  TestBed.configureTestingModule({ providers: [{ provide: ApiClient, useValue: api }] });
  return { api, media: TestBed.inject(MediaClient) };
}

describe('MediaClient (PP6.9)', () => {
  it('sends only the list options given, by name', async () => {
    const { api, media } = setup();
    await media.list('apple-pie', { limit: 24, status: 'ready', mine: true, cursor: 'abc' });
    await media.list('apple-pie', { mine: false, cursor: '' });

    expect(api.calls.map((c) => [c.path, c.options])).toEqual([
      [
        'sites/apple-pie/media',
        { query: { limit: 24, cursor: 'abc', status: 'ready', mine: true } },
      ],
      ['sites/apple-pie/media', { query: {} }],
    ]);
  });

  it('reads a photo field by field, and anything else is not one', async () => {
    expect(readPhoto(PHOTO)).toEqual(PHOTO);
    for (const broken of [
      { ...PHOTO, status: 'done' },
      { ...PHOTO, problem: 'virus' },
      { ...PHOTO, focalX: 1001 },
      { ...PHOTO, width: 1.5 },
      { ...PHOTO, id: 'not-an-id' },
      { ...PHOTO, version: '' },
      { ...PHOTO, createdAt: 'yesterday' },
    ]) {
      expect(readPhoto(broken)).toBeNull();
    }

    const { api, media } = setup();
    api.answer = {
      ok: true,
      status: 200,
      value: { items: [{ ...PHOTO, type: 'gif' }], nextCursor: null },
    };
    const result = await media.list('apple-pie');
    expect(result.ok ? null : result.problem.code).toBe('unexpected-error');
  });

  it('sends a change with its key, a delete with its key, and a file with its name', async () => {
    const { api, media } = setup();
    api.answer = { ok: true, status: 200, value: PHOTO };
    const change = {
      version: '4',
      altText: null,
      caption: 'Best warm',
      credit: null,
      focalX: 1,
      focalY: 2,
    };
    await media.update('apple-pie', PHOTO.id, change, 'key-1');
    api.answer = { ok: true, status: 204, value: undefined };
    expect(await media.delete('apple-pie', PHOTO.id, 'key-2')).toEqual({
      ok: true,
      status: 204,
      value: undefined,
    });
    api.answer = {
      ok: true,
      status: 201,
      value: {
        id: PHOTO.id,
        fileName: 'a+b é.jpg',
        type: 'jpeg',
        sizeBytes: 1,
        status: 'staged',
        createdAt: PHOTO.createdAt,
      },
    };
    const uploaded = await media.upload('apple-pie', new File(['x'], 'a+b é.jpg'));

    expect(api.calls[0]).toEqual({
      method: 'PUT',
      path: `sites/apple-pie/media/${PHOTO.id}`,
      options: { body: change, idempotencyKey: 'key-1' },
    });
    expect(api.calls[1]).toEqual({
      method: 'DELETE',
      path: `sites/apple-pie/media/${PHOTO.id}`,
      options: { idempotencyKey: 'key-2' },
    });
    expect(api.calls[2].path).toBe('sites/apple-pie/media');
    expect((api.calls[2].options as { query: unknown }).query).toEqual({ fileName: 'a+b é.jpg' });
    expect(uploaded.ok).toBe(true);
  });

  it("names a photo's picture under the admin API, one segment per value", () => {
    const { media } = setup();
    expect(media.previewUrl('apple-pie', PHOTO.id)).toBe(
      `/api/v1/sites/apple-pie/media/${PHOTO.id}/preview`,
    );
    expect(() => media.previewUrl('apple-pie', '..')).toThrow();
  });

  it("reads where a refused delete's photo is used, and nothing from anything else", () => {
    const problem = readProblem(
      409,
      {
        type: 'about:blank',
        title: 'This photo is still used on your blog.',
        status: 409,
        code: 'photo-in-use',
        traceId: 't',
        uses: [
          {
            kind: 'post',
            id: PHOTO.id,
            title: 'Apple pie',
            inTrash: false,
            places: ['featured-image', 'body'],
          },
          { kind: 'post', id: null, title: null, inTrash: true, places: ['published'] },
        ],
      },
      null,
    );
    expect(usesOf(problem)).toEqual([
      {
        kind: 'post',
        id: PHOTO.id,
        title: 'Apple pie',
        inTrash: false,
        places: ['featured-image', 'body'],
      },
      { kind: 'post', id: null, title: null, inTrash: true, places: ['published'] },
    ]);
    expect(usesOf({ ...problem, code: 'photo-not-found' })).toBeNull();
    expect(
      usesOf({
        ...problem,
        extensions: {
          uses: [{ kind: 'post', id: null, title: null, inTrash: false, places: ['crust'] }],
        },
      }),
    ).toBeNull();
    // A problem with only the standard members carries no extensions at all.
    expect(
      readProblem(404, { title: 'Gone', status: 404, code: 'photo-not-found', traceId: 't' }, null)
        .extensions,
    ).toBeUndefined();
  });

  // The picker offers only what a post can show: ready photos that were prepared, each with its picture.
  it("offers the picker only ready photos readers can be sent, with each one's picture and words", async () => {
    const { api } = setup();
    api.answer = {
      ok: true,
      status: 200,
      value: {
        items: [
          PHOTO,
          { ...PHOTO, id: '1b1c2d3e-4f5a-4b6c-8d7e-9f0a1b2c3d4e', problem: 'not-prepared' },
        ],
        nextCursor: 'next',
      },
    };
    const page = await TestBed.inject(MEDIA_LIBRARY).list('apple-pie', 'cur');

    expect(api.calls[0].options).toEqual({ query: { limit: 48, cursor: 'cur', status: 'ready' } });
    expect(page).toEqual({
      ok: true,
      status: 200,
      value: {
        items: [
          {
            id: PHOTO.id,
            name: 'pie.jpg',
            width: 4032,
            height: 3024,
            altText: 'A pie cooling',
            previewUrl: `/api/v1/sites/apple-pie/media/${PHOTO.id}/preview`,
          },
        ],
        nextCursor: 'next',
      },
    });
  });
});
