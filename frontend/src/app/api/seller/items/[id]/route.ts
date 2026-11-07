import type { NextRequest } from "next/server";
import { proxySeller } from "@/lib/seller-proxy";

export const runtime = "nodejs";
export const dynamic = "force-dynamic";

/** AC-9: PUT /api/seller/items/{id} → Catalog /api/vendor/items/{id}. */
export async function PUT(
  request: NextRequest,
  context: { params: Promise<{ id: string }> },
) {
  const { id } = await context.params;
  const body = await request.text();

  return proxySeller(request, {
    method: "PUT",
    path: `/api/vendor/items/${encodeURIComponent(id)}`,
    body,
  });
}

/** AC-9: DELETE /api/seller/items/{id} → Catalog /api/vendor/items/{id}. */
export async function DELETE(
  request: NextRequest,
  context: { params: Promise<{ id: string }> },
) {
  const { id } = await context.params;

  return proxySeller(request, {
    method: "DELETE",
    path: `/api/vendor/items/${encodeURIComponent(id)}`,
  });
}
