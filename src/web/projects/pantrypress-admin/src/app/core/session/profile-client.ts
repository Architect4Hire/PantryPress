import { inject, Injectable } from '@angular/core';
import { ApiClient } from '../api/api-client';
import { toApiPath } from '../api/api-path';
import { ApiResult, isRecord, UNEXPECTED_CODE, UNEXPECTED_TITLE } from '../api/api-problem';

/** The signed-in account's own profile (PP5.19a): what they are called where their writing is named. */
export interface AccountProfile {
  /** Their name, exactly as they typed it, or null until they say. */
  readonly displayName: string | null;
}

/** The account was closed as the request ran (404); there is nothing to read or write any more. */
export const ACCOUNT_NOT_FOUND_CODE = 'account-not-found';

/**
 * The signed-in account's profile, on ApiService's admin surface through the gateway (PP5.19a): one name per account,
 * the same on every blog it writes for. Every call is about the caller's own account - the route names no account, and
 * the gateway says who is asking - so nothing here can read or change anybody else's name.
 *
 * The route takes no `Idempotency-Key`, so no name is kept in a stored answer: setting the name the account already has
 * changes nothing and answers again, which makes a repeat safe without one.
 */
@Injectable({ providedIn: 'root' })
export class ProfileClient {
  private readonly api = inject(ApiClient);
  private readonly path = toApiPath('account/profile');

  /** The caller's profile. */
  async get(): Promise<ApiResult<AccountProfile>> {
    return read(await this.api.get<unknown>(this.path));
  }

  /**
   * Replaces the caller's profile and answers with it as it then stands. `displayName` is sent exactly as the person
   * typed it - spaces, case, and all, since the API keeps it that way - and null clears it.
   */
  async set(displayName: string | null): Promise<ApiResult<AccountProfile>> {
    return read(await this.api.put<unknown>(this.path, { body: { displayName } }));
  }
}

function read(result: ApiResult<unknown>): ApiResult<AccountProfile> {
  if (!result.ok) {
    return result;
  }
  const profile = readAccountProfile(result.value);
  return profile === null
    ? {
        ok: false,
        problem: { status: result.status, code: UNEXPECTED_CODE, title: UNEXPECTED_TITLE },
      }
    : { ok: true, status: result.status, value: profile };
}

/** The API's `AccountProfile`: a string name or null, and nothing else read. Anything else is not one. */
export function readAccountProfile(body: unknown): AccountProfile | null {
  if (!isRecord(body)) {
    return null;
  }
  const name = body['displayName'];
  if (name !== null && typeof name !== 'string') {
    return null;
  }
  return { displayName: name };
}
