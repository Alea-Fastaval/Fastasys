import { Component } from '@angular/core';
import { TranslatePipe } from '@shared/pipes';

@Component({
  selector: 'app-access-preview-ended',
  imports: [TranslatePipe],
  template: `
    <main class="page-container">
      <h1>{{ titleKey | translate }}</h1>
      <p>{{ 'accessPreview.endedBody' | translate }}</p>
    </main>
  `,
})
export class AccessPreviewEnded {
  protected readonly titleKey = 'accessPreview.endedTitle';
}
