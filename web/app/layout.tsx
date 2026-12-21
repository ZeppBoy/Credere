import type { Metadata } from "next";
import Link from "next/link";
import "./globals.css";

export const metadata: Metadata = {
  title: "Credere — banker workbench",
  description:
    "Loan servicing + AI augmentation. Portfolio project. See the repo README for current status.",
};

export default function RootLayout({
  children,
}: Readonly<{
  children: React.ReactNode;
}>) {
  return (
    <html lang="en">
      <body className="min-h-screen bg-background text-foreground antialiased">
        <header className="border-b border-border">
          <nav aria-label="Main" className="mx-auto flex max-w-6xl items-center gap-6 px-6 py-3 text-sm">
            <Link href="/" className="text-base font-semibold tracking-tight">Credere</Link>
            <Link href="/" className="hover:underline">Dashboard</Link>
            <Link href="/applications" className="hover:underline">Applications</Link>
            <Link href="/loans" className="hover:underline">Loans</Link>
            <span className="ml-auto" />
            <Link href="/api/auth/signout" className="text-muted-foreground hover:underline">Sign out</Link>
          </nav>
        </header>
        <main className="mx-auto max-w-6xl px-6 py-8">{children}</main>
      </body>
    </html>
  );
}
