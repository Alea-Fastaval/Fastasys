export function dkkFormatter(language: string): Intl.NumberFormat {
  return new Intl.NumberFormat(language === 'da' ? 'da-DK' : 'en-GB', {
    style: 'currency',
    currency: 'DKK',
  });
}
