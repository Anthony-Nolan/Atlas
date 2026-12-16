#!/usr/bin/env bash
# Runs the in-process Data Refresh tests of this folder (the build output of Atlas.MatchingAlgorithm.Test.DataRefresh)
# against SQL Server, Azurite, the Service Bus emulator and Redis, started here in containers. Needs Docker with Linux
# containers and the .NET 10 runtime, as an ubuntu-latest agent has them. Published with the build output in the
# "Tests" artifact of the Atlas build, so the E2E pipeline runs the tests and the containers of the build it tests.
#
# Usage: run-in-containers.sh <results folder> [dotnet test filter]
# Writes the results to the folder twice: as TRX, and as NUnit XML (nunit/Atlas.MatchingAlgorithm.Test.DataRefresh.xml),
# which holds the Testiny cases of the tests.
# The containers have the versions of build-pipeline-run-tests.yml: keep them the same.
set -euo pipefail

resultsFolder="${1:?Give the folder for the test results}"
mkdir -p "$resultsFolder"
# NUnit takes a relative path from the folder of the tests, not from the current one.
resultsFolder="$(cd "$resultsFolder" && pwd)"
filter="${2:-}"
here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"

# The containers run on this agent only, so the password never leaves it.
saPassword="${SQL_SA_PASSWORD:-Atlas-In-Process-Tests-1}"

# Removed on exit, also after a failure, and before a start: a run before this one on the same machine (a self-hosted
# agent, or locally) may have left them, and their names are fixed.
containers=(atlas-sql atlas-azurite atlas-redis atlas-servicebus-emulator)
sampler=""
cleanUp() {
  if [ -n "$sampler" ]; then kill "$sampler" 2> /dev/null || true; fi
  docker rm -f "${containers[@]}" > /dev/null 2>&1 || true
}
trap cleanUp EXIT
cleanUp

docker run -d --name atlas-sql -e ACCEPT_EULA=Y -e MSSQL_SA_PASSWORD="$saPassword" -p 1433:1433 \
  mcr.microsoft.com/mssql/server:2022-CU27-ubuntu-22.04
docker run -d --name atlas-azurite -p 10000:10000 -p 10001:10001 -p 10002:10002 \
  mcr.microsoft.com/azure-storage/azurite:3.37.0 azurite --blobHost 0.0.0.0 --queueHost 0.0.0.0 --tableHost 0.0.0.0 --skipApiVersionCheck
docker run -d --name atlas-redis -p 6379:6379 redis:7.4

waitFor() {
  local description="$1" attempts="$2" container="$3"
  shift 3
  for attempt in $(seq 1 "$attempts"); do
    if "$@" > /dev/null 2>&1; then
      echo "$description is ready"
      return 0
    fi
    sleep 2
  done
  docker logs "$container"
  echo "##vso[task.logissue type=error]$description did not start"
  return 1
}

waitFor "SQL Server" 60 atlas-sql \
  docker exec atlas-sql /opt/mssql-tools18/bin/sqlcmd -C -S localhost -U sa -P "$saPassword" -Q "SELECT 1" -b
waitFor "Azurite" 30 atlas-azurite bash -c "echo > /dev/tcp/127.0.0.1/10002"
waitFor "Redis" 30 atlas-redis docker exec atlas-redis redis-cli ping

# The emulator stores its entities in the SQL Server above, so it starts after it. It needs one entity in its
# configuration; each test creates its own topics through the administration port.
config="$(mktemp -d)/Config.json"
cat > "$config" <<'JSON'
{
  "UserConfig": {
    "Namespaces": [
      {
        "Name": "sbemulatorns",
        "Queues": [],
        "Topics": [
          {
            "Name": "topic.1",
            "Properties": { "DefaultMessageTimeToLive": "PT1H", "DuplicateDetectionHistoryTimeWindow": "PT20S", "RequiresDuplicateDetection": false },
            "Subscriptions": [
              {
                "Name": "subscription.1",
                "Properties": { "DeadLetteringOnMessageExpiration": false, "DefaultMessageTimeToLive": "PT1H", "LockDuration": "PT1M", "MaxDeliveryCount": 3, "RequiresSession": false }
              }
            ]
          }
        ]
      }
    ],
    "Logging": { "Type": "Console" }
  }
}
JSON
docker run -d --name atlas-servicebus-emulator --add-host=host.docker.internal:host-gateway \
  -p 5672:5672 -p 5300:5300 \
  -e SQL_SERVER=host.docker.internal:1433 -e MSSQL_SA_PASSWORD="$saPassword" -e ACCEPT_EULA=Y \
  -e SQL_WAIT_INTERVAL=0 -e EMULATOR_HTTP_PORT=5300 \
  -v "$config:/ServiceBus_Emulator/ConfigFiles/Config.json" \
  mcr.microsoft.com/azure-messaging/servicebus-emulator:2.0.1
waitFor "Service Bus emulator" 60 atlas-servicebus-emulator curl --fail --silent http://localhost:5300/health

# The memory of the containers while the tests run, for the go / no-go of running them on an agent.
( while true; do docker stats --no-stream --format '{{.Name}} {{.MemUsage}}' >> "$resultsFolder/container-memory.txt"; sleep 15; done ) &
sampler=$!

export RUN_DATA_REFRESH_IN_PROCESS_TESTS=1
export InProcessTests__SqlServerConnection="Data Source=localhost,1433;User ID=sa;Password=$saPassword;TrustServerCertificate=True;"
status=0
dotnet test "$here/Atlas.MatchingAlgorithm.Test.DataRefresh.dll" \
  --logger trx --logger "console;verbosity=normal" --results-directory "$resultsFolder" \
  ${filter:+--filter "$filter"} \
  -- NUnit.TestOutputXml="$resultsFolder/nunit" || status=$?

kill "$sampler" 2> /dev/null || true
sampler=""
echo "Peak memory of each container (sampled every 15 s):"
awk '{print $1, $2}' "$resultsFolder/container-memory.txt" | sort -k1,1 -k2,2h | awk '{peak[$1]=$2} END {for (name in peak) print "  " name, peak[name]}'
exit $status
