import type { NextRequest } from "next/server";
import { proxyBooking } from "@/lib/auth/proxy";

export const runtime = "nodejs";
export const dynamic = "force-dynamic";

/** AC-13: POST /api/bookings → Booking (Bearer + X-Market + Idempotency-Key). */
export async function POST(request: NextRequest) {
  const body = await request.text();

  return proxyBooking(request, {
    method: "POST",
    path: "/api/bookings",
    body,
  });
}
