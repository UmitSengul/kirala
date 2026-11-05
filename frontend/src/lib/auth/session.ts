import { cookies } from "next/headers";
import { ACCESS_COOKIE, ID_COOKIE } from "./cookies";

export type Session = {
  signedIn: boolean;
  name?: string;
  email?: string;
};

type IdClaims = {
  given_name?: unknown;
  name?: unknown;
  email?: unknown;
};

/**
 * Sunucu bileşenleri için oturum özeti (AC-17). Yalnız httpOnly çerez varlığına
 * ve ID token'ın **görünen ad** claim'lerine bakar; yetki kararı buradan
 * verilmez (yetki Booking tarafında token doğrulamasıyla verilir).
 */
export async function getSession(): Promise<Session> {
  const store = await cookies();

  if (!store.get(ACCESS_COOKIE)?.value) {
    return { signedIn: false };
  }

  const idToken = store.get(ID_COOKIE)?.value;
  let claims: IdClaims = {};

  if (idToken) {
    try {
      const payload = idToken.split(".")[1];
      claims = JSON.parse(
        Buffer.from(payload, "base64url").toString("utf8"),
      ) as IdClaims;
    } catch {
      claims = {};
    }
  }

  return {
    signedIn: true,
    name:
      typeof claims.given_name === "string"
        ? claims.given_name
        : typeof claims.name === "string"
          ? claims.name
          : undefined,
    email: typeof claims.email === "string" ? claims.email : undefined,
  };
}
