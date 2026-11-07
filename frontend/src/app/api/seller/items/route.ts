import type { NextRequest } from "next/server";
import { proxySeller } from "@/lib/seller-proxy";

export const runtime = "nodejs";
export const dynamic = "force-dynamic";

/** AC-9: GET /api/seller/items → Catalog /api/vendor/items (Bearer + X-Market). */
export async function GET(request: NextRequest) {
  const query = request.nextUrl.search;

  return proxySeller(request, {
    method: "GET",
    path: `/api/vendor/items${query}`,
  });
}

/** AC-9: POST /api/seller/items → Catalog /api/vendor/items. */
export async function POST(request: NextRequest) {
  const body = await request.text();

  return proxySeller(request, {
    method: "POST",
    path: "/api/vendor/items",
    body,
  });
}
