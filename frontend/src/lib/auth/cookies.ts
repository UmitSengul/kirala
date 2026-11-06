import type { NextResponse } from "next/server";
import { cookieSecure } from "./config";

/**
 * P16/D-P16-2: BFF oturum çerezi yalnız opak `sid` taşır (token yok).
 */
export const SID_COOKIE = "kirala.sid";

/**
 * P15 ve öncesinin token çerezleri. **Yazılmaz**; yalnız AC-7 temizliği için
 * adları korunur (bkz. `clearLegacyCookies`).
 */
export const LEGACY_ACCESS_COOKIE = "kirala.at";
export const LEGACY_REFRESH_COOKIE = "kirala.rt";
export const LEGACY_ID_COOKIE = "kirala.id";

export const LEGACY_COOKIE_NAMES = [
  LEGACY_ACCESS_COOKIE,
  LEGACY_REFRESH_COOKIE,
  LEGACY_ID_COOKIE,
] as const;

/** Geçici OIDC çerezleri (AC-10): 10 dakika ömür. */
export const STATE_COOKIE = "kirala.state";
export const NONCE_COOKIE = "kirala.nonce";
export const VERIFIER_COOKIE = "kirala.verifier";

const TEMP_COOKIE_MAX_AGE = 600;
const DEFAULT_REFRESH_MAX_AGE = 1800;

const baseOptions = {
  httpOnly: true,
  sameSite: "lax" as const,
  secure: cookieSecure,
  path: "/",
};

export type AuthTokens = {
  access_token: string;
  refresh_token?: string;
  id_token: string;
  expires_in?: number;
  refresh_expires_in?: number;
};

/** Access/refresh token ömrü: Keycloak'ın refresh ömrü esas alınır. */
export function tokenMaxAge(tokens: Pick<AuthTokens, "expires_in" | "refresh_expires_in">): number {
  if (typeof tokens.refresh_expires_in === "number" && tokens.refresh_expires_in > 0) {
    return tokens.refresh_expires_in;
  }

  if (typeof tokens.expires_in === "number" && tokens.expires_in > 0) {
    return tokens.expires_in;
  }

  return DEFAULT_REFRESH_MAX_AGE;
}

/**
 * AC-1/AC-2: yalnız `kirala.sid` yazılır. Değer 32 bayt base64url (43 karakter);
 * HttpOnly + SameSite=Lax + path=/ (+ https şemasında Secure).
 */
export function setSessionCookie(response: NextResponse, sid: string, maxAge: number): void {
  response.cookies.set(SID_COOKIE, sid, { ...baseOptions, maxAge });
}

export function clearSessionCookie(response: NextResponse): void {
  clearCookie(response, SID_COOKIE);
}

/** AC-7/D-P16-6: eski `kirala.at/rt/id` çerezleri silinir; yazılmaz. */
export function clearLegacyCookies(response: NextResponse): void {
  for (const name of LEGACY_COOKIE_NAMES) {
    clearCookie(response, name);
  }
}

/** AC-10: state/nonce/verifier httpOnly, SameSite=Lax, Max-Age=600. */
export function setTempCookie(response: NextResponse, name: string, value: string): void {
  response.cookies.set(name, value, { ...baseOptions, maxAge: TEMP_COOKIE_MAX_AGE });
}

export function clearCookie(response: NextResponse, name: string): void {
  response.cookies.set(name, "", { ...baseOptions, maxAge: 0 });
}

export function clearTempCookies(response: NextResponse): void {
  clearCookie(response, STATE_COOKIE);
  clearCookie(response, NONCE_COOKIE);
  clearCookie(response, VERIFIER_COOKIE);
}
