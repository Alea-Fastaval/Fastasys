import { describe, it, expect } from 'vitest';
import { readFile } from 'fs';

describe('Translation JSONs', () => {
  it('Key sets are equal', () => {
    readFile('public/assets/i18n/en.json', (err, data) => {
      if (err) throw err;
      expect(data.length).toBeGreaterThan(0);
      const dataAsString: string = data.toString();
      const props = propertiesToArray(JSON.parse(dataAsString) as object);
      expect(props.length).toBeGreaterThan(0);

      readFile('public/assets/i18n/da.json', (err_da, data_da) => {
        if (err_da) throw err_da;
        expect(data_da.length).toBeGreaterThan(0);
        const dataAsString: string = data_da.toString();
        const props_da = propertiesToArray(JSON.parse(dataAsString) as object);
        expect(props_da.length).toBeGreaterThan(0);
        expect(props.length).toEqual(props_da.length);
        expect(props).toEqual(props_da);
      });
    });
  });
});

function propertiesToArray(obj: object): string[] {
  const isObject = (val: any): boolean => (val && typeof val === 'object' && !Array.isArray(val)) as boolean;

  const addDelimiter = (a: string, b: string) => (a ? `${a}.${b}` : b);

  const paths = (obj = {}, head = ''): string[] => {
    return Object.entries<object>(obj).reduce<string[]>((product, [key, value]) => {
      const fullPath: string = addDelimiter(head, key);
      return isObject(value) ? product.concat(paths(value, fullPath)) : product.concat(fullPath);
    }, []);
  };

  return paths(obj);
}
