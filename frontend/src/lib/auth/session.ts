import { cookies } from "next/headers";
import { SID_COOKIE } from "./cookies";
import {
  DEFAULT_SESSION_TTL_SECONDS,
  SessionStoreUnavailable,
  readSession,
  touchSession,
  type SessionRecord,
} from "./session-store";

export type Session = {
  signedIn: boolean;
  /** Redis erişilemedi (yalnız görünüm bileşenleri için güvenli varsayılan). */
  unavailable?: boolean;
  name?: string;
  email?: string;
  /** Yalnız sunucu tarafı: Booking çağrılarında Bearer olarak kullanılır. */
  accessToken?: string;
  /** Access token son kullanma zamanı (epoch ms); RSC yenileme yapmaz. */
  accessTokenExpiresAt?: number;
  /**
   * D-P25-6: access token payload'ındaki `realm_access.roles`. Yalnız UX kapısıdır;
   * gerçek yetki kararı Catalog'un JWT doğrulamasıdır.
   */
  roles: string[];
};

export type GetSessionOptions = {
  /**
   * AC-6: `true` ise Redis hatası `SessionStoreUnavailable` olarak fırlar.
   * "Rezervasyonlarım" sayfası bunu kullanıp hata paneli gösterir. Layout'taki
   * `SiteHeader` gibi salt görünüm bileşenleri varsayılan (false) ile çağırır ve
   * Redis kesintisinde tüm sayfaların 500'e düşmesi engellenir.
   */
  throwOnUnavailable?: boolean;
};

type IdClaims = {
  given_name?: unknown;
  name?: unknown;
  email?: unknown;
};

type AccessClaims = {
  realm_access?: { roles?: unknown };
  roles?: unknown;
};

/**
 * D-P25-6: Keycloak access token payload'ındaki realm rollerini okur. `sid` çerezindeki
 * opak oturum kaydının access token'ı imza doğrulaması yapılmadan **yalnız görüntü** için
 * çözülür; Catalog her istekte Bearer'ı kendi doğrular. Token çereze sızmaz.
 */
function readRoles(accessToken?: string): string[] {
  if (!accessToken) {
    return [];
  }

  try {
    const payload = accessToken.split(".")[1];
    if (!payload) {
      return [];
    }

    const claims = JSON.parse(
      Buffer.from(payload, "base64url").toString("utf8"),
    ) as AccessClaims;

    const roles = claims.realm_access?.roles ?? claims.roles;

    return Array.isArray(roles)
      ? roles.filter((role): role is string => typeof role === "string")
      : [];
  } catch {
    return [];
  }
}

/**
 * Sunucu bileşenleri için oturum özeti (AC-17 + P16/AC-3). Çerezden yalnız
 * opak `sid` okunur; görünen ad/e-posta Redis'teki ID token claim'lerinden
 * çözülür. Yetki kararı buradan verilmez (yetki Booking tarafında token
 * doğrulamasıyla verilir).
 *
 * AC-6: Redis erişilemezse `{ signedIn: false }` **sessizce dönmez**. Sayfa
 * `getSession({ throwOnUnavailable: true })` ile `SessionStoreUnavailable`
 * alır ve hata paneli gösterir; salt görünüm bileşenleri (`SiteHeader`) ise
 * `unavailable: true` ile güvenli varsayılana düşer (500 yok).
 * Çerezdeki JWT'ye hiç bakılmaz.
 */
export async function getSession(
  options: GetSessionOptions = {},
): Promise<Session> {
  const store = await cookies();
  const sid = store.get(SID_COOKIE)?.value;

  if (!sid) {
    return { signedIn: false, roles: [] };
  }

  let record: SessionRecord | null;

  try {
    record = await readSession(sid);

    if (record) {
      // D-P16-3: sayfa okuması da kayan TTL'i tazeler (çerez RSC'de yazılamaz).
      await touchSession(sid, DEFAULT_SESSION_TTL_SECONDS);
    }
  } catch (error) {
    if (error instanceof SessionStoreUnavailable) {
      if (options.throwOnUnavailable) {
        throw error;
      }

      // Görünüm bileşenleri 500'e düşmesin ama "oturum yok" da denmesin.
      return { signedIn: false, unavailable: true, roles: [] };
    }

    throw error;
  }

  if (!record) {
    return { signedIn: false, roles: [] };
  }

  let claims: IdClaims = {};

  if (record.id) {
    try {
      const payload = record.id.split(".")[1];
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
    accessToken: record.at,
    accessTokenExpiresAt: record.atExp,
    roles: readRoles(record.at),
  };
}
