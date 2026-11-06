import { randomBytes } from "node:crypto";
import { createClient, type RedisClientType } from "redis";

/**
 * P16/D-P16-1: BFF oturum deposu (Redis). Token'lar tarayıcıya hiç inmez;
 * çerez yalnız opak `sid` taşır ve oturum kaydı `bff:session:{sid}` altında
 * TTL ile tutulur. Bu modül yalnız `runtime = "nodejs"` yollarında kullanılır.
 */

/** Oturum ömrü varsayılanı (Keycloak `refresh_expires_in`), saniye. */
export const DEFAULT_SESSION_TTL_SECONDS = 1800;

/** D-P16-3: kalan TTL yarısın altına düşünce kayan tazeleme yapılır. */
export function shouldExtend(remainingSeconds: number, ttlSeconds: number): boolean {
  return remainingSeconds >= 0 && remainingSeconds * 2 < ttlSeconds;
}

export type SessionRecord = {
  /** Access token (JWT) — yalnız sunucu tarafında kullanılır. */
  at: string;
  /** Refresh token (JWT) — yalnız sunucu tarafında kullanılır. */
  rt: string;
  /** ID token (JWT) — logout `id_token_hint` için saklanır. */
  id: string;
  /** Access token son kullanma zamanı, epoch ms. */
  atExp: number;
  /** Oturum oluşturulma zamanı, epoch ms. */
  createdAt: number;
};

/**
 * AC-6/D-P16-5: Redis erişilemezse fırlar; çağıranlar `503 auth.unavailable`
 * üretir (sessiz 500 veya token'sız geçiş yok).
 */
export class SessionStoreUnavailable extends Error {
  constructor(cause?: unknown) {
    super("session store unavailable");
    this.name = "SessionStoreUnavailable";
    this.cause = cause;
  }
}

type SessionRedisClient = RedisClientType;

type RedisHolder = {
  client?: SessionRedisClient;
  connecting?: Promise<SessionRedisClient>;
};

/**
 * D-P16 risk önlemi: Next dev/HMR'de modül yeniden yüklenirken yeni bağlantı
 * açılmasın diye istemci `globalThis` üzerinde tutulur.
 */
const globalForRedis = globalThis as typeof globalThis & {
  __kiralaSessionRedis?: RedisHolder;
};

function holder(): RedisHolder {
  globalForRedis.__kiralaSessionRedis ??= {};
  return globalForRedis.__kiralaSessionRedis;
}

function createSessionRedisClient(): SessionRedisClient {
  const client = createClient({
    url: process.env.REDIS_URL ?? "redis://redis:6379",
    // Fail-closed (AC-6): çevrimdışıyken komut kuyruğa alınıp istek asılı
    // kalmasın; hemen hata verip 503'e dönülsün.
    disableOfflineQueue: true,
    socket: {
      connectTimeout: 2000,
      // Kısa deneme sonrası vazgeç; sonraki istek yeni bağlantı dener.
      reconnectStrategy: (retries) => (retries >= 3 ? false : Math.min(retries * 100, 500)),
    },
  });

  // Token değeri loglanmaz; yalnız bağlantı hatası mesajı.
  client.on("error", (error: Error) => {
    console.error("redis session store error:", error.message);
  });

  return client;
}

async function getRedisClient(): Promise<SessionRedisClient> {
  const state = holder();

  if (state.client?.isReady) {
    return state.client;
  }

  if (state.connecting) {
    return state.connecting;
  }

  const client = state.client ?? createSessionRedisClient();
  state.client = client;

  if (client.isOpen) {
    // Soket açık ama henüz hazır değil (yeniden bağlanıyor): komutlar
    // `disableOfflineQueue` ile hata verir → çağıran 503 üretir.
    return client;
  }

  const connecting = (async (): Promise<SessionRedisClient> => {
    try {
      await client.connect();
      return client;
    } catch (error) {
      if (state.client === client) {
        state.client = undefined;
      }

      try {
        if (client.isOpen) {
          await client.disconnect();
        }
      } catch {
        // Bağlantı zaten kapanmış olabilir; asıl hata aşağıda fırlatılır.
      }

      throw new SessionStoreUnavailable(error);
    }
  })();

  state.connecting = connecting;

  try {
    return await connecting;
  } finally {
    if (state.connecting === connecting) {
      state.connecting = undefined;
    }
  }
}

/** Redis komutunu çalıştırır; her türlü depo hatasını `SessionStoreUnavailable`'a sarar. */
async function withRedis<T>(operation: (client: SessionRedisClient) => Promise<T>): Promise<T> {
  let client: SessionRedisClient;

  try {
    client = await getRedisClient();
  } catch (error) {
    if (error instanceof SessionStoreUnavailable) {
      throw error;
    }

    throw new SessionStoreUnavailable(error);
  }

  try {
    return await operation(client);
  } catch (error) {
    throw new SessionStoreUnavailable(error);
  }
}

/** D-P16-2: 32 rastgele bayt → base64url (43 karakter), çerez değeri. */
export function newSessionId(): string {
  return randomBytes(32).toString("base64url");
}

function sessionKey(sid: string): string {
  return `bff:session:${sid}`;
}

function refreshLockKey(sid: string): string {
  return `bff:refresh-lock:${sid}`;
}

function isSessionRecord(value: unknown): value is SessionRecord {
  if (typeof value !== "object" || value === null) {
    return false;
  }

  const record = value as Partial<SessionRecord>;

  return (
    typeof record.at === "string" &&
    typeof record.rt === "string" &&
    typeof record.id === "string" &&
    typeof record.atExp === "number" &&
    Number.isFinite(record.atExp) &&
    typeof record.createdAt === "number" &&
    Number.isFinite(record.createdAt)
  );
}

export async function readSession(sid: string): Promise<SessionRecord | null> {
  if (!sid) {
    return null;
  }

  return withRedis(async (client) => {
    const raw = await client.get(sessionKey(sid));

    if (raw === null) {
      return null;
    }

    let parsed: unknown;

    try {
      parsed = JSON.parse(raw);
    } catch {
      // Bozuk kayıt oturum sayılmaz; anahtar TTL ile düşer.
      await client.del(sessionKey(sid));
      return null;
    }

    if (!isSessionRecord(parsed)) {
      await client.del(sessionKey(sid));
      return null;
    }

    return parsed;
  });
}

export async function writeSession(
  sid: string,
  record: SessionRecord,
  ttlSeconds: number,
): Promise<void> {
  await withRedis(async (client) => {
    await client.set(sessionKey(sid), JSON.stringify(record), {
      expiration: { type: "EX", value: Math.max(1, Math.floor(ttlSeconds)) },
    });
  });
}

/**
 * D-P16-3 kayan TTL: kalan süre yarısın altındaysa TTL'i yeniler.
 * @returns TTL gerçekten uzatıldıysa `true` (çağıran çerez `Max-Age`'i de tazeler).
 */
export async function touchSession(sid: string, ttlSeconds: number): Promise<boolean> {
  return withRedis(async (client) => {
    const remaining = await client.ttl(sessionKey(sid));

    if (remaining < 0) {
      // Anahtar yok (`-2`) ya da expiry'siz (`-1`): tazeleme yapılmaz.
      return false;
    }

    if (!shouldExtend(remaining, ttlSeconds)) {
      return false;
    }

    await client.expire(sessionKey(sid), Math.max(1, Math.floor(ttlSeconds)));
    return true;
  });
}

export async function deleteSession(sid: string): Promise<void> {
  await withRedis(async (client) => {
    await client.del(sessionKey(sid));
  });
}

/** D-P16-4: `SET bff:refresh-lock:{sid} 1 NX PX <ms>` — tek uçuş kilidi. */
export async function acquireRefreshLock(sid: string, ms: number): Promise<boolean> {
  return withRedis(async (client) => {
    const result = await client.set(refreshLockKey(sid), "1", {
      condition: "NX",
      expiration: { type: "PX", value: Math.max(1, Math.floor(ms)) },
    });

    return result === "OK";
  });
}

export async function releaseRefreshLock(sid: string): Promise<void> {
  await withRedis(async (client) => {
    await client.del(refreshLockKey(sid));
  });
}

function sleep(ms: number): Promise<void> {
  return new Promise((resolve) => {
    setTimeout(resolve, ms);
  });
}

/**
 * AC-4/D-P16-4: kilidi kaybeden istek, kazananın yazdığı yeni oturumu bekler.
 * `oldAt`'ten farklı bir access token görülürse kayıt döner; süre dolarsa
 * `null` (çağıran 401 üretir). Redis hatası yukarı fırlar (503).
 */
export async function waitForNewAccessToken(
  sid: string,
  oldAt: string,
  timeoutMs: number,
): Promise<SessionRecord | null> {
  const deadline = Date.now() + timeoutMs;

  while (Date.now() < deadline) {
    const record = await readSession(sid);

    if (!record) {
      return null;
    }

    if (record.at !== oldAt) {
      return record;
    }

    await sleep(100);
  }

  return null;
}
