import createNextIntlPlugin from "next-intl/plugin";

const withNextIntl = createNextIntlPlugin("./src/i18n/request.ts");

const basePath = process.env.NEXT_PUBLIC_BASE_PATH || undefined;

export default withNextIntl({
  reactStrictMode: true,
  ...(basePath === undefined ? {} : { basePath }),
  // Docker imajı: yalnız çalışması için gereken dosyaları taşıyan çıktı.
  output: "standalone",
});
