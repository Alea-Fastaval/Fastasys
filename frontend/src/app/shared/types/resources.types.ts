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

export interface WearItem {
  id: number;
  name: string;
  description: string;
  price: number;
  size: string;
  stock: number;
}

export interface Room {
  id: number;
  name: string;
  location: string;
  capacity: number;
  description: string;
  size?: number;
}

export interface OrderFoodDto {
  participantId: number;
  foodTypeId: number;
  date: string;
  quantity?: number;
}

export interface OrderWearDto {
  participantId: number;
  wearItemId: number;
  quantity?: number;
}
