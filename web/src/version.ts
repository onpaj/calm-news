/** The version readers see: the build `1.4.2+<commit>` without the commit. */
export const displayVersion = (build: string | undefined): string => build?.split('+')[0] || 'local'
