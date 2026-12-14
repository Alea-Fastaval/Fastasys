import { fastasysIcons } from '@shared/components/icons';
import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { ApplicationConfig, provideBrowserGlobalErrorListeners, provideZonelessChangeDetection } from '@angular/core';
import { provideRouter } from '@angular/router';
import { fastasysZorroConfig } from '@shared/components/zorro-config';
import { da_DK, provideNzI18n } from 'ng-zorro-antd/i18n';
import { tokenInterceptor } from '@shared/interceptors';
import { routes } from './app.routes';

export const appConfig: ApplicationConfig = {
  providers: [
    fastasysIcons,
    fastasysZorroConfig,
    provideNzI18n(da_DK),
    provideBrowserGlobalErrorListeners(),
    provideZonelessChangeDetection(),
    provideRouter(routes),
    provideHttpClient(withInterceptors([tokenInterceptor])),
  ],
};
