import { provideNzConfig } from 'ng-zorro-antd/core/config';
import { fastasysIcons } from './app/shared/components/icons';

export default [fastasysIcons, provideNzConfig({ icon: { nzTheme: 'fill' } })];
