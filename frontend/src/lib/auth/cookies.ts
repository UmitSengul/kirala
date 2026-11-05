import type { NextResponse } from "next/server";
import { cookieSecure } from "./config";

/** Oturum çerezleri (AC-12): token'lar yalnız httpOnly çerezde. */
export const ACCESS_COOKIE = "kirala.at";
export const REFRESH_COOKIE = "kirala.rt";
export const ID_COOKIE = "kirala.id";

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

/** AC-12: access/refresh/id token httpOnly çerezlerde, refresh ömrü kadar. */
export function setAuthCookies(response: NextResponse, tokens: AuthTokens): void {
  const maxAge = tokenMaxAge(tokens);

  response.cookies.set(ACCESS_COOKIE, tokens.access_token, { ...baseOptions, maxAge });
  response.cookies.set(ID_COOKIE, tokens.id_token, { ...baseOptions, maxAge });

  if (tokens.refresh_token) {
    response.cookies.set(REFRESH_COOKIE, tokens.refresh_token, { ...baseOptions, maxAge });
  }
}

/** Refresh sonrası yalnız access (ve varsa yeni refresh) çerezini tazeler. */
export function setRefreshedAuthCookies(
  response: NextResponse,
  tokens: Pick<AuthTokens, "access_token" | "refresh_token" | "expires_in" | "refresh_expires_in">,
): void {
  const maxAge = tokenMaxAge(tokens);

  response.cookies.set(ACCESS_COOKIE, tokens.access_token, { ...baseOptions, maxAge });

  if (tokens.refresh_token) {
    response.cookies.set(REFRESH_COOKIE, tokens.refresh_token, { ...baseOptions, maxAge });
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

export function clearAuthCookies(response: NextResponse): void {
  clearCookie(response, ACCESS_COOKIE);
  clearCookie(response, REFRESH_COOKIE);
  clearCookie(response, ID_COOKIE);
}
