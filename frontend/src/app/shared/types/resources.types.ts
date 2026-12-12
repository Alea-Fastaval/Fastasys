import { ActivitySchedule } from './activities.types';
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
  isSleepingRoom: boolean;
  canBook: boolean;
  description: string;
  size?: number;
  schedules: ActivitySchedule[];
}

export interface CreateRoomDto {
  name: string;
  location: string;
  capacity: number;
  isSleepingRoom: boolean;
  canBook: boolean;
  description: string;
}

export interface UpdateRoomDto {
  name: string | undefined;
  location: string | undefined;
  capacity: number | undefined;
  isSleepingRoom: boolean | undefined;
  canBook: boolean | undefined;
  description: string | undefined;
}
