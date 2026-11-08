/**
 * BFF OIDC yapılandırması (D-P6-5/6).
 *
 * `AUTH_URL` tarayıcının gördüğü origin'dir (CSRF karşılaştırması ve
 * `post_logout_redirect_uri` için). `AUTH_KEYCLOAK_ISSUER` yalnız ID token `iss`
 * doğrulamasında kullanılır; token/JWKS/authorize taşıması ayrı env'lerden gelir
 * (compose'da iç adres, laptop dev'de dış adres).
 */

function stripTrailingSlash(value: string): string {
  return value.replace(/\/+$/, "");
}

const issuer = stripTrailingSlash(
  process.env.AUTH_KEYCLOAK_ISSUER ?? "http://keycloak:8081/realms/kirala",
);

function issuerEndpoint(path: string): string {
  return `${issuer}/protocol/openid-connect/${path}`;
}

const appUrl = stripTrailingSlash(
  process.env.AUTH_URL ?? "http://localhost:3000",
);

export const authConfig = {
  /** Tarayıcı origin'i; yönlendirme ve CSRF kontrolünün referansı. */
  appUrl,
  /** Yalnız `iss` claim'i için beklenen değer. */
  issuer,
  clientId: process.env.AUTH_CLIENT_ID ?? "kirala-web",
  /** Tarayıcının gittiği authorize adresi (dış adres). */
  authorizeUrl: process.env.AUTH_AUTHORIZE_URL ?? issuerEndpoint("auth"),
  /** Sunucudan çağrılan token adresi. */
  tokenUrl: process.env.AUTH_TOKEN_URL ?? issuerEndpoint("token"),
  /** Sunucudan çağrılan JWKS adresi. */
  jwksUrl: process.env.AUTH_JWKS_URL ?? issuerEndpoint("certs"),
  /** Logout'ta kullanılan end_session adresi. */
  endSessionUrl: process.env.AUTH_END_SESSION_URL ?? issuerEndpoint("logout"),
  /** Sunucu tarafı Booking adresi (tarayıcıya sızmaz). */
  bookingApiUrl: stripTrailingSlash(
    process.env.BOOKING_API_URL ?? "http://localhost:5082",
  ),
  scope: "openid profile email",
} as const;

/** Keycloak'a kayıtlı callback adresi. */
export const callbackUrl = `${authConfig.appUrl}/api/auth/callback`;

/** Tarayıcının gördüğü origin (port dahil). */
export const appOrigin = new URL(authConfig.appUrl).origin;

/** Uygulamanın path tabanı (kök yayında "" ; `/kirala` gibi). */
export const appBasePath = stripTrailingSlash(new URL(authConfig.appUrl).pathname);

/**
 * Çerez `Secure` bayrağı üretimde açıktır. Yerel compose HTTP üzerinden
 * çalıştığı için NODE_ENV yerine gerçek şemaya bakılır: HTTPS'te Secure.
 */
export const cookieSecure = new URL(authConfig.appUrl).protocol === "https:";
