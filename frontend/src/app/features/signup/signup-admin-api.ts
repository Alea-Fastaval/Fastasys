import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import {
  DeletedSignupSubmissions,
  ResetSignup,
  ResetSignupResult,
  SignupConfigModule,
  SignupFormPage,
  SignupFormPageSummary,
  SignupSettings,
  SignupTexts,
  UnconfirmedSignupSubmission,
  UpdateSignupConfigValue,
  UpdateSignupDates,
  UpdateSignupFormPage,
} from '@shared/types';

const form = '/api/management/signup-form';
const submissions = '/api/management/signup-submissions';

export interface SignupFormRepairResult {
  pagesRepaired: number;
  configModulesAdded: number;
}

@Injectable({ providedIn: 'root' })
export class SignupAdminApi {
  private readonly http = inject(HttpClient);

  public settings() {
    return this.http.get<SignupSettings>('/api/management/signup-settings');
  }
  public updateDates(request: UpdateSignupDates) {
    return this.http.put<SignupSettings>('/api/management/signup-settings/dates', request);
  }
  public updatePublicRelease(request: { enabled: boolean; releaseRevision: number; datesRevision: number }) {
    return this.http.put<SignupSettings>('/api/management/signup-settings/public-release', request);
  }
  public pages() {
    return this.http.get<SignupFormPageSummary[]>(form + '/pages');
  }
  public createPage(request: { key: string; slug: SignupTexts; title: SignupTexts }) {
    return this.http.post<SignupFormPage>(form + '/pages', request);
  }
  public reorderPages(request: { pages: { key: string; revision: number }[] }) {
    return this.http.put<SignupFormPageSummary[]>(form + '/page-order', request);
  }
  public page(key: string) {
    return this.http.get<SignupFormPage>(form + '/pages/' + encodeURIComponent(key));
  }
  public updatePage(key: string, values: UpdateSignupFormPage) {
    return this.http.put<SignupFormPage>(form + '/pages/' + encodeURIComponent(key), values);
  }
  public repairForm() {
    return this.http.post<SignupFormRepairResult>(form + '/repair', { confirmed: true });
  }
  public configs() {
    return this.http.get<SignupConfigModule[]>(form + '/config');
  }
  public updateConfig(key: string, values: UpdateSignupConfigValue) {
    return this.http.put<SignupConfigModule>(form + '/config/' + encodeURIComponent(key) + '/value', values);
  }
  public submissions() {
    return this.http.get<UnconfirmedSignupSubmission[]>(submissions);
  }
  public deleteSubmission(id: number) {
    return this.http.delete(`${submissions}/${id}`);
  }
  public deleteAllSubmissions() {
    return this.http.delete<DeletedSignupSubmissions>(submissions);
  }
  public reset(values: ResetSignup) {
    return this.http.post<ResetSignupResult>('/api/management/signup-reset', values);
  }
}
