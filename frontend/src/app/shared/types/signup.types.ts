// The signup form's pages and config modules, in the previous system's JSON shape (include/signup/pages/*.json and
// include/signup/config/*.json). The keys are the document's own ("en"/"da", "infosys_id"), not camelCase, because the
// signup reads the documents as they are.

export type JsonValue = string | number | boolean | null | JsonValue[] | { [key: string]: JsonValue };
export type JsonObject = Record<string, JsonValue>;

// A text in both languages
export interface SignupTexts {
  en: string;
  da: string;
}

export interface SignupFormPageSummary {
  key: string;
  order: number;
  slug: SignupTexts | null;
  title: SignupTexts | null;
  revision: number;
  modules?: string[];
}

export interface SignupFormPage {
  key: string;
  revision: number;
  definition: JsonObject;
}

export interface UpdateSignupFormPage {
  revision: number;
  definition: JsonObject;
}

export interface SignupConfigModule {
  key: string;
  revision: number;
  definition: JsonObject;
}

// One value in a config module, found by its keys; a list entry by its index
export interface UpdateSignupConfigValue {
  path: string[];
  value: string | number | boolean;
}

export interface SignupSubmission {
  email: string;
  formDataJson: string;
}
