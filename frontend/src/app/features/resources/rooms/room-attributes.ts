export const ROOM_ATTRIBUTE_NAME_LIMIT = 100;
export const ROOM_ATTRIBUTES_API = '/api/room-attributes';
export const ROOM_ATTRIBUTE_TYPES = ['boolean', 'integer', 'text', 'longText', 'dropdown'] as const;
export type RoomAttributeType = (typeof ROOM_ATTRIBUTE_TYPES)[number];

export interface RoomAttributeOption {
  readonly id: string;
  readonly label: string;
}

export interface RoomAttributeDefinition {
  readonly id: number;
  readonly name: string;
  readonly type: RoomAttributeType;
  readonly options: readonly RoomAttributeOption[];
}

export interface RoomAttributeValue {
  readonly definitionId: number;
  readonly value: boolean | number | string;
}

export const ROOM_ATTRIBUTE_TYPE_KEY = {
  boolean: 'resources.roomAttributeBoolean',
  integer: 'resources.roomAttributeInteger',
  text: 'resources.roomAttributeText',
  longText: 'resources.roomAttributeLongText',
  dropdown: 'resources.roomAttributeSelect',
} satisfies Record<RoomAttributeType, string>;
