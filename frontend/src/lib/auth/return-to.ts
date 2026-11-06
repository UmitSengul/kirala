import { appOrigin } from "./config";

/**
 * AC-10: `returnTo` yalnız yerel yoldur — `/` ile başlar, `//` ile başlamaz.
 * Yüzde-kodlanmış varyantlar (`/%2F%2Fevil.com`) da reddedilir; şema/dış
 * origin kabul edilmez. Geçersiz her değer `/` olur.
 */
export function sanitizeReturnTo(raw: string | null | undefined): string {
  if (!raw) {
    return "/";
  }

  if (!raw.startsWith("/") || raw.startsWith("//") || raw.startsWith("/\\")) {
    return "/";
  }

  let resolved: URL;

  try {
    resolved = new URL(raw, appOrigin);
  } catch {
    return "/";
  }

  if (resolved.origin !== appOrigin) {
    return "/";
  }

  let decoded: string;

  try {
    decoded = decodeURIComponent(raw);
  } catch {
    return "/";
  }

  if (!decoded.startsWith("/") || decoded.startsWith("//") || decoded.startsWith("/\\")) {
    return "/";
  }

  try {
    if (new URL(decoded, appOrigin).origin !== appOrigin) {
      return "/";
    }
  } catch {
    return "/";
  }

  return raw;
}
