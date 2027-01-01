#!/usr/bin/env bash
# Creates or updates the Azure resources. Needs az login, gh auth login and the API keys in .env.
# Safe to repeat: passwords are generated once and then read back from Key Vault.
set -euo pipefail
cd "$(dirname "$0")/.."

GROUP=rg-calmnews
LOCATION=${LOCATION:-westeurope}

set -a
# shellcheck disable=SC1091
source .env
set +a

az provider register --namespace Microsoft.Communication --wait
az group create --name "$GROUP" --location "$LOCATION" --output none

OPERATOR=$(az ad signed-in-user show --query id --output tsv)
# The signed-in person may read the secrets: for the admin and worker keys and for the next run of this script.
allow_operator() {
  az role assignment create --role 'Key Vault Secrets User' --assignee-object-id "$OPERATOR" --assignee-principal-type User \
    --scope "$1" --output none
}

# Plain assignments, so that a failed command stops the script. A password may be generated only when
# the vault has certainly never had one: a new one would cut the running application off its database.
VAULT=$(az keyvault list --resource-group "$GROUP" --query '[0].name' --output tsv)
STORED=""
if [ -n "$VAULT" ]; then
  VAULT_ID=$(az keyvault show --name "$VAULT" --query id --output tsv)
  allow_operator "$VAULT_ID"
  for attempt in $(seq 20); do
    if STORED=$(az keyvault secret list --vault-name "$VAULT" --query '[].name' --output tsv); then break; fi
    [ "$attempt" -lt 20 ] || { echo "Cannot read $VAULT" >&2; exit 1; }
    sleep 10 # a new role takes a while to apply
  done
fi

if grep -qx 'Database--Password' <<<"$STORED"; then
  DATABASE_PASSWORD=$(az keyvault secret show --vault-name "$VAULT" --name Database--Password --query value --output tsv)
else
  DATABASE_PASSWORD=$(openssl rand -hex 24)
fi
if grep -qx 'Admin--Key' <<<"$STORED"; then
  ADMIN_KEY=$(az keyvault secret show --vault-name "$VAULT" --name Admin--Key --query value --output tsv)
else
  ADMIN_KEY=$(openssl rand -hex 24)
fi
if grep -qx 'Worker--Key' <<<"$STORED"; then
  WORKER_KEY=$(az keyvault secret show --vault-name "$VAULT" --name Worker--Key --query value --output tsv)
else
  WORKER_KEY=$(openssl rand -hex 24)
fi

IMAGE_TAG=none
WEBAPP=$(az webapp list --resource-group "$GROUP" --query '[0].name' --output tsv)
if [ -n "$WEBAPP" ]; then
  RUNNING=$(az webapp config show --resource-group "$GROUP" --name "$WEBAPP" --query linuxFxVersion --output tsv)
  IMAGE_TAG=${RUNNING##*:}
fi

REPOSITORY=$(gh repo view --json nameWithOwner --jq .nameWithOwner)
GITHUB_SUBJECT=$(gh api "repos/$REPOSITORY/actions/oidc/customization/sub" --jq .sub_claim_prefix):ref:refs/heads/main
export DATABASE_PASSWORD ADMIN_KEY WORKER_KEY IMAGE_TAG GITHUB_SUBJECT

az deployment group create --resource-group "$GROUP" --name calmnews --parameters infra/main.bicepparam --output none
output() { az deployment group show --resource-group "$GROUP" --name calmnews --query "properties.outputs.$1.value" --output tsv; }

VAULT=$(output vault)
VAULT_ID=$(az keyvault show --name "$VAULT" --query id --output tsv)
allow_operator "$VAULT_ID"

CLIENT=$(output deployClientId)
REGISTRY=$(output registry)
WEBAPP=$(output webApp)
TENANT=$(az account show --query tenantId --output tsv)
SUBSCRIPTION=$(az account show --query id --output tsv)
gh variable set AZURE_CLIENT_ID --body "$CLIENT"
gh variable set AZURE_TENANT_ID --body "$TENANT"
gh variable set AZURE_SUBSCRIPTION_ID --body "$SUBSCRIPTION"
gh variable set AZURE_REGISTRY --body "$REGISTRY"
gh variable set AZURE_WEBAPP --body "$WEBAPP"
echo "Ready: $(output url)"
