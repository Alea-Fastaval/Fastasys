export type MealPeriod = 'Breakfast' | 'Lunch' | 'Dinner';
export type FoodDiet = 'Standard' | 'Vegetarian' | 'Vegan';

export interface FoodType {
  id: number;
  name: string;
  nameEnglish: string;
  descriptionDanish?: string;
  descriptionEnglish?: string;
  isOfferedInSignup?: boolean;
  price: number;
  isActive: boolean;
  mealPeriod: MealPeriod | null;
  diet: FoodDiet | null;
}

// A dish on a day in the Mad part of the participant's edit page (api/participants/:id/food)
export interface ParticipantFoodChoice {
  foodTypeId: number;
  // The day it is served, e.g. "2027-03-25"
  date: string;
  nameDanish: string;
  nameEnglish: string;
  mealPeriod: MealPeriod | null;
  diet: FoodDiet | null;
}

// One of the participant's food orders: its portions, and how many of them are handed out or offered on the food
// marketplace (the portions can't go below that)
export interface ParticipantFoodOrder extends ParticipantFoodChoice {
  quantity: number;
  allocated: number;
}

export interface ParticipantFood {
  participantId: number;
  orders: ParticipantFoodOrder[];
  choices: ParticipantFoodChoice[];
}

export interface ParticipantFoodOrderFieldsDto {
  foodTypeId: number;
  date: string;
  quantity: number;
}

// The edit page's "Opdater": the orders the participant should have
export interface UpdateParticipantFoodDto {
  orders: ParticipantFoodOrderFieldsDto[];
}

export interface BookingRoomOption {
  id: number;
  name: string;
  location: string;
}

export interface Room {
  id: number;
  name: string;
  location: string;
  capacity: number;
  description: string;
  size?: number;
}
