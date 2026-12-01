import { TestBed } from '@angular/core/testing';
import { ApiClient, ApiReadOptions, ApiWriteOptions } from '../api/api-client';
import { ApiPath } from '../api/api-path';
import { ApiResult } from '../api/api-problem';
import { ProfileClient, readAccountProfile } from './profile-client';

class FakeApi {
  readonly calls: { method: string; path: ApiPath; options: ApiWriteOptions }[] = [];
  answer: ApiResult<unknown> = { ok: true, status: 200, value: { displayName: null } };
  get = (path: ApiPath, options: ApiReadOptions = {}) => this.take('GET', path, options);
  put = (path: ApiPath, options: ApiWriteOptions = {}) => this.take('PUT', path, options);
  private take(method: string, path: ApiPath, options: ApiWriteOptions) {
    this.calls.push({ method, path, options });
    return Promise.resolve(this.answer);
  }
}

describe('ProfileClient', () => {
  let api: FakeApi;
  let client: ProfileClient;

  beforeEach(() => {
    api = new FakeApi();
    TestBed.configureTestingModule({ providers: [{ provide: ApiClient, useValue: api }] });
    client = TestBed.inject(ProfileClient);
  });

  it('reads the profile from the account route, which names no account', async () => {
    api.answer = { ok: true, status: 200, value: { displayName: 'Robin Baker' } };

    const result = await client.get();

    expect(api.calls[0]).toMatchObject({ method: 'GET', path: 'account/profile', options: {} });
    expect(result).toEqual({ ok: true, status: 200, value: { displayName: 'Robin Baker' } });
  });

  // The API keeps a name exactly as it is given, so nothing is trimmed, cased, or dropped on the way out.
  it('sends the name exactly as it was given, and null to clear it, with no idempotency key', async () => {
    const name = "  Robin  O'Nuñez 🍋 ";
    api.answer = { ok: true, status: 200, value: { displayName: name } };

    const result = await client.set(name);

    expect(api.calls[0]).toEqual({
      method: 'PUT',
      path: 'account/profile',
      options: { body: { displayName: name } },
    });
    expect(result.ok && result.value.displayName).toBe(name);

    api.answer = { ok: true, status: 200, value: { displayName: null } };
    await client.set(null);
    expect(api.calls[1].options).toEqual({ body: { displayName: null } });
  });

  it('passes a refusal through as it stands, with its field errors', async () => {
    const problem = {
      status: 400,
      code: 'validation-failed',
      title: 'Check the details and try again.',
      errors: { displayName: ['Take out the line breaks and hidden characters.'] },
    };
    api.answer = { ok: false, problem };

    expect(await client.set('Robin\nBaker')).toEqual({ ok: false, problem });
  });

  it('turns an answer it cannot read into an unexpected failure, both ways', async () => {
    for (const body of [null, 'Robin', { displayName: 5 }, { displayName: ['Robin'] }, {}]) {
      api.answer = { ok: true, status: 200, value: body };

      const read = await client.get();
      const written = await client.set('Robin');

      for (const result of [read, written]) {
        expect(result.ok).toBe(false);
        expect(!result.ok && result.problem.code).toBe('unexpected-error');
        expect(!result.ok && result.problem.status).toBe(200);
      }
    }
  });

  describe('readAccountProfile', () => {
    it('reads a name and no name, and nothing else', () => {
      expect(readAccountProfile({ displayName: 'Robin Baker' })).toEqual({
        displayName: 'Robin Baker',
      });
      expect(readAccountProfile({ displayName: null })).toEqual({ displayName: null });
      // Anything the answer carries besides the name is not read, so a new field cannot reach a screen unasked.
      expect(readAccountProfile({ displayName: 'Robin', email: 'cook@example.test' })).toEqual({
        displayName: 'Robin',
      });
    });

    it('refuses a body that is not a profile', () => {
      for (const body of [null, undefined, 5, 'Robin', [{ displayName: 'Robin' }], {}]) {
        expect(readAccountProfile(body)).toBeNull();
      }
    });
  });
});
