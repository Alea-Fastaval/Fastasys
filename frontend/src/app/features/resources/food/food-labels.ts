import { TranslationService } from '@shared/services';
import { FoodType } from '@shared/types';
import { FoodServing } from './food-api';

export function dishLabel(type: FoodType, translation: TranslationService, includeDiet: boolean): string {
  const name = translation.currentLang() === 'en' ? type.nameEnglish || type.name : type.name;
  if (!includeDiet) return name;
  const diet = translation.translate(type.diet ? 'foodManagement.diets.' + type.diet : 'foodManagement.unclassified');
  return `${name} (${diet})`;
}

export function groupServingsByDay(servings: readonly FoodServing[]): [string, FoodServing[]][] {
  const groups = new Map<string, FoodServing[]>();
  for (const serving of servings) {
    const group = groups.get(serving.date) ?? [];
    group.push(serving);
    groups.set(serving.date, group);
  }
  return [...groups];
}

export function formatServingDate(date: string, language: string): string {
  return new Intl.DateTimeFormat(language, { dateStyle: 'full', timeZone: 'UTC' }).format(new Date(date));
}
