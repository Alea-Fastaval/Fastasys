export function canOpenDevelopmentPreview(enabled: boolean, devMode: boolean, hostname: string): boolean {
  return enabled && devMode && ['localhost', '127.0.0.1', '[::1]'].includes(hostname);
}
