import type { ButtonHTMLAttributes } from "react";

type Variant = "primary" | "ghost" | "amber";

const styles: Record<Variant, string> = {
  primary: "bg-[var(--brand)] text-white hover:bg-[var(--brand-dark)]",
  ghost: "border border-[var(--line)] bg-transparent text-[var(--ink)] hover:bg-white",
  amber: "bg-[var(--amber)] text-[#241a06] hover:brightness-105",
};

export function Button({
  variant = "primary",
  className = "",
  ...props
}: ButtonHTMLAttributes<HTMLButtonElement> & { variant?: Variant }) {
  return (
    <button
      className={`inline-flex items-center justify-center gap-2 rounded-xl px-4 py-2.5 text-sm font-semibold transition ${styles[variant]} ${className}`}
      {...props}
    />
  );
}
