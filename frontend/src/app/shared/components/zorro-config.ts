import { provideNzConfig } from 'ng-zorro-antd/core/config';

export const fastasysZorroConfig = provideNzConfig({
  icon: { nzTheme: 'fill' },
  // Keep editors and confirmations open if a gesture ends on their backdrop.
  modal: { nzMaskClosable: false },
  drawer: { nzMaskClosable: false },
});
