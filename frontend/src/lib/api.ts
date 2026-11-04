export type Problem = {
  type?: string;
  title?: string;
  status?: number;
  code?: string;
  errors?: Record<string, string[]>;
};

// Sunucu tarafı adres (compose'da http://catalog:8080). Tarayıcıdan çağrı yapılmaz.
const baseUrl =
  process.env.CATALOG_API_URL ??
  process.env.NEXT_PUBLIC_API_URL ??
  "http://localhost:5080";

const timeoutMs = Number(process.env.API_TIMEOUT_MS ?? 5000);

export class ApiError extends Error {
  constructor(public readonly problem: Problem) {
    super(problem.code ?? problem.title ?? "request.failed");
  }
}

export async function api<T>(path: string, init?: RequestInit): Promise<T> {
  const response = await fetch(`${baseUrl}${path}`, {
    ...init,
    headers: {
      "Content-Type": "application/json",
      "Accept-Language": "en",
      ...(init?.headers ?? {}),
    },
    cache: "no-store",
    signal: init?.signal ?? AbortSignal.timeout(timeoutMs),
  });

  if (!response.ok) {
    const problem = (await response.json().catch(() => ({}))) as Problem;
    throw new ApiError(problem);
  }

  return (await response.json()) as T;
}
