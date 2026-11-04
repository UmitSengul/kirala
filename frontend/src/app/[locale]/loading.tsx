import { Skeleton } from "@/components/ui/skeleton";

export default function Loading() {
  return (
    <section className="px-6 py-14" aria-busy="true" aria-live="polite">
      <div className="mx-auto max-w-6xl">
        <Skeleton className="mb-6 h-7 w-56" />
        <div className="grid gap-5 sm:grid-cols-2 lg:grid-cols-3">
          {Array.from({ length: 6 }, (_, index) => (
            <div key={index} className="rounded-2xl border border-[var(--line)] bg-[var(--surface)] p-4">
              <Skeleton className="aspect-[4/3] w-full" />
              <Skeleton className="mt-4 h-4 w-3/4" />
              <Skeleton className="mt-3 h-4 w-1/3" />
            </div>
          ))}
        </div>
      </div>
    </section>
  );
}
