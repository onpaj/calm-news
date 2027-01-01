const MERGE = /^Merge (pull request|branch|remote-tracking branch|tag|commit) /
// Only with the line git adds, because without it a revert releases nothing.
const REVERT = /^Revert "[^]*^This reverts commit [0-9a-f]+/m

export default {
  extends: ['@commitlint/config-conventional'],
  // The default list also lets through messages that release nothing, such as fixup! or v1.2.3.
  defaultIgnores: false,
  ignores: [(message) => MERGE.test(message), (message) => REVERT.test(message)],
  rules: {
    'body-max-line-length': [0],
    'footer-max-line-length': [0],
  },
}
