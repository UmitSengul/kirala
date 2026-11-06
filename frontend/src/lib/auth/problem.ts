import { NextResponse } from "next/server";

/**
 * RFC 7807 problem+json; istemci `code`'u çevirir (conventions).
 * BFF hata kodları: auth.state_mismatch, auth.login_failed,
 * auth.unauthenticated, auth.csrf, booking.unavailable.
 */
export function problemResponse(status: number, code: string): NextResponse {
  const body = {
    type: `https://kirala.dev/problems/${code}`,
    title: code,
    status,
    code,
  };

  return new NextResponse(JSON.stringify(body), {
    status,
    headers: {
      "Content-Type": "application/problem+json; charset=utf-8",
      "Cache-Control": "no-store",
    },
  });
}
