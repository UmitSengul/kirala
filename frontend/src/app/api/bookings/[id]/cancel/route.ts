import type { NextRequest } from "next/server";
import { proxyBooking } from "@/lib/auth/proxy";

export const runtime = "nodejs";
export const dynamic = "force-dynamic";

/** AC-13: POST /api/bookings/{id}/cancel → Booking. */
export async function POST(
  request: NextRequest,
  context: { params: Promise<{ id: string }> },
) {
  const { id } = await context.params;
  const body = await request.text();

  return proxyBooking(request, {
    method: "POST",
    path: `/api/bookings/${encodeURIComponent(id)}/cancel`,
    body: body.length > 0 ? body : null,
  });
}
