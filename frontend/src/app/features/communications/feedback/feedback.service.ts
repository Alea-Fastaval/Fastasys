import { HttpClient } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';

export const feedbackCategories = ['feature', 'bug', 'design', 'functionality', 'other'] as const;
export type FeedbackCategory = (typeof feedbackCategories)[number];

export interface FeedbackRequest {
  name: string | null;
  message: string;
  categories: FeedbackCategory[];
}

@Injectable({ providedIn: 'root' })
export class FeedbackService {
  private readonly http = inject(HttpClient);

  public send(request: FeedbackRequest) {
    return this.http.post<null>('/api/feedback', request);
  }
}
