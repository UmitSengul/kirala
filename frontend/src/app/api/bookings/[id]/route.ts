import type { NextRequest } from "next/server";
import { proxyBooking } from "@/lib/auth/proxy";

export const runtime = "nodejs";
export const dynamic = "force-dynamic";

/** AC-13: GET /api/bookings/{id} → Booking (sahiplik Booking'de). */
export async function GET(
  request: NextRequest,
  context: { params: Promise<{ id: string }> },
) {
  const { id } = await context.params;

  return proxyBooking(request, {
    method: "GET",
    path: `/api/bookings/${encodeURIComponent(id)}`,
  });
}
