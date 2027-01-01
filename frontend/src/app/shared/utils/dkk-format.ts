const locale = (language: string) => (language === 'da' ? 'da-DK' : 'en-GB');
const decimals = { minimumFractionDigits: 2, maximumFractionDigits: 2 } as const;

export function dkkFormatter(language: string): Intl.NumberFormat {
  return new Intl.NumberFormat(locale(language), {
    ...decimals,
    style: 'currency',
    currency: 'DKK',
    currencyDisplay: language === 'da' ? 'symbol' : 'code',
  });
}

// Suppress the sign of a value that rounds to zero cents.
const roundedZero = (amount: number) => (Math.abs(amount) < 0.005 ? 0 : amount);
const amounts = { da: dkkFormatter('da'), en: dkkFormatter('en') };
const numbers = { da: new Intl.NumberFormat('da-DK', decimals), en: new Intl.NumberFormat('en-GB', decimals) };
export function formatDkk(amount: number | null | undefined, language: string): string {
  return amount == null ? '' : amounts[language === 'da' ? 'da' : 'en'].format(roundedZero(amount));
}

export function formatDkkNumber(amount: number, language: string): string {
  return numbers[language === 'da' ? 'da' : 'en'].format(roundedZero(amount));
}
