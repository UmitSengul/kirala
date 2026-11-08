/**
 * VPS path yayını (ör. `/kirala`). `NEXT_PUBLIC_BASE_PATH` derleme anında gömülür;
 * local/dev'de boştur. Next.js `basePath` yalnız `Link`/router/asset'lere otomatik
 * uygulanır; ham `<a>`, `<form action>` ve `fetch()` yolları bu yardımcıyı kullanır.
 */
export const basePath = process.env.NEXT_PUBLIC_BASE_PATH ?? "";

export function withBasePath(path: string): string {
  if (!basePath) return path;
  return `${basePath}${path.startsWith("/") ? path : `/${path}`}`;
}
