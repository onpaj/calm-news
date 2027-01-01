using 'main.bicep'

// From the environment, so that secrets are neither in the repository nor on the command line.
param githubSubject = readEnvironmentVariable('GITHUB_SUBJECT')
param imageTag = readEnvironmentVariable('IMAGE_TAG', 'none')
param databasePassword = readEnvironmentVariable('DATABASE_PASSWORD')
param adminKey = readEnvironmentVariable('ADMIN_KEY')
param workerKey = readEnvironmentVariable('WORKER_KEY')
param anthropicApiKey = readEnvironmentVariable('ANTHROPIC_API_KEY')
param openAiApiKey = readEnvironmentVariable('OPENAI_API_KEY')
