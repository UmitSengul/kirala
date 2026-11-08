import type { NextRequest } from "next/server";
import { proxySeller } from "@/lib/seller-proxy";

export const runtime = "nodejs";
export const dynamic = "force-dynamic";

/**
 * AC-7 / D-P27-7: POST /api/seller/payouts → Settlement /api/settlement/me/payouts.
 * `Origin` CSRF kontrolü + oturum (`sid` → Redis → `Bearer`) `proxySeller` içindedir;
 * `Idempotency-Key` istemciden aynen aktarılır.
 */
export async function POST(request: NextRequest) {
  const body = await request.text();

  return proxySeller(request, {
    method: "POST",
    path: "/api/settlement/me/payouts",
    body,
    target: "settlement",
  });
}
