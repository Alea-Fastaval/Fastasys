export type MealPeriod = 'Breakfast' | 'Lunch' | 'Dinner';
export type FoodDiet = 'Standard' | 'Vegetarian' | 'Vegan';

export interface FoodType {
  id: number;
  name: string;
  nameEnglish: string;
  price: number;
  isActive: boolean;
  mealPeriod: MealPeriod | null;
  diet: FoodDiet | null;
}

export interface Room {
  id: number;
  name: string;
  location: string;
  capacity: number;
  description: string;
  size?: number;
}
