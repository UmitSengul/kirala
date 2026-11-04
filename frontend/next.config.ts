import createNextIntlPlugin from "next-intl/plugin";

const withNextIntl = createNextIntlPlugin("./src/i18n/request.ts");

export default withNextIntl({
  reactStrictMode: true,
  // Docker imajı: yalnız çalışması için gereken dosyaları taşıyan çıktı.
  output: "standalone",
});
