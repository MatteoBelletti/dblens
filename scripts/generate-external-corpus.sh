#!/usr/bin/env bash
# Regenerates the external migration corpus: the SQL `dotnet ef migrations script` writes for the migrations of
# public projects, one script per migration (from the one before it), under
# tests/DbLens.Tests/Fixtures/ExternalCorpus/<project>/<context>/. check_migration_safety is tested on those scripts
# (MigrationExternalCorpusTests); see the README next to them for the sources, commits and licences.
#
#   scripts/generate-external-corpus.sh <dotnet/eShop checkout> <dotnet-architecture/eShopOnWeb checkout>
#
# A migration only needs its own file, its Designer and a DbContext type to be scripted, so each project is reduced
# to those: the migrations of the checkout, an empty DbContext class per context, and a design-time factory. The
# model snapshots are left out (a snapshot is read to add a migration, never to script one, and eShop's newest are
# written for an EF Core major later than the one the tool here is). Nothing of the project is run or compiled
# besides its migrations.
set -euo pipefail

root="$(cd "$(dirname "$0")/.." && pwd)"
out="$root/tests/DbLens.Tests/Fixtures/ExternalCorpus"
eshop="${1:?path of a dotnet/eShop checkout}"
onweb="${2:?path of a dotnet-architecture/eShopOnWeb checkout}"
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
ef=10.0.15

dotnet tool install dotnet-ef --version "$ef" --tool-path "$work/tool" > /dev/null

# reduce <project> <provider: Npgsql|SqlServer> <checkout> <migrations folder>=<context type>...
# <context type> is the namespace-qualified name the migrations' [DbContext(typeof(...))] refers to.
reduce() {
  local project="$1" provider="$2" checkout="$3"; shift 3
  local dir="$work/$project"
  mkdir -p "$dir"

  local use contexts="" packages="" interfaces=()
  if [[ $provider == Npgsql ]]; then
    use='UseNpgsql("Host=localhost;Database=none", o => o.UseVector())'
    packages='<PackageReference Include="Npgsql.EntityFrameworkCore.PostgreSQL" Version="10.0.3" /><PackageReference Include="Pgvector.EntityFrameworkCore" Version="0.3.0" />'
  else
    use='UseSqlServer("Server=none;Database=none")'
    packages='<PackageReference Include="Microsoft.EntityFrameworkCore.SqlServer" Version="'"$ef"'" />'
  fi

  local spec folder type name namespace
  for spec in "$@"; do
    folder="${spec%%=*}"; type="${spec#*=}"; name="${type##*.}"; namespace="${type%.*}"
    mkdir -p "$dir/$name"
    cp "$checkout/$folder"/2*.cs "$dir/$name/"
    contexts+="namespace $namespace { public class $name(DbContextOptions<$name> o) : DbContext(o); }"$'\n'
    interfaces+=("IDesignTimeDbContextFactory<$type>")
  done

  {
    echo "using Microsoft.EntityFrameworkCore;"
    echo "using Microsoft.EntityFrameworkCore.Design;"
    printf '%s' "$contexts"
    echo "public class Factories : $(IFS=,; echo "${interfaces[*]}")"
    echo "{"
    for spec in "$@"; do
      type="${spec#*=}"
      echo "    $type IDesignTimeDbContextFactory<$type>.CreateDbContext(string[] a) => new(new DbContextOptionsBuilder<$type>().$use.Options);"
    done
    echo "}"
  } > "$dir/Contexts.cs"

  cat > "$dir/Reduced.csproj" <<PROJ
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <Nullable>disable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <NoWarn>\$(NoWarn);CS1591;CS8981;CS0108</NoWarn>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Microsoft.EntityFrameworkCore.Design" Version="$ef" PrivateAssets="all" />
    $packages
  </ItemGroup>
</Project>
PROJ
  dotnet build "$dir" -v quiet -nologo > "$work/build.log" || { cat "$work/build.log"; exit 1; }

  for spec in "$@"; do
    folder="${spec%%=*}"; type="${spec#*=}"; name="${type##*.}"
    local target="$out/$project/$name"
    rm -rf "$target" && mkdir -p "$target"
    # The migration code as the project wrote it (not the Designer, which is the model it ends at), then its script.
    for f in "$dir/$name"/2*.cs; do [[ $f == *.Designer.cs ]] || cp "$f" "$target/"; done
    mapfile -t ids < <("$work/tool/dotnet-ef" migrations list --project "$dir" --context "$name" --no-build --no-connect 2> /dev/null | grep -E '^[0-9]{14}_')
    previous=0
    for id in "${ids[@]}"; do
      "$work/tool/dotnet-ef" migrations script "$previous" "$id" --project "$dir" --context "$name" --no-build --output "$target/$id.sql" > /dev/null
      previous="$id"
    done
    echo "$project/$name: ${#ids[@]} migrations"
  done
}

reduce eShop Npgsql "$eshop/src" \
  "Ordering.Infrastructure/Migrations=eShop.Ordering.Infrastructure.OrderingContext" \
  "Identity.API/Data/Migrations=eShop.Identity.API.Data.ApplicationDbContext" \
  "Catalog.API/Infrastructure/Migrations=eShop.Catalog.API.Infrastructure.CatalogContext" \
  "Webhooks.API/Migrations=Webhooks.API.Infrastructure.WebhooksContext"

reduce eShopOnWeb SqlServer "$onweb/src/Infrastructure" \
  "Data/Migrations=Microsoft.eShopWeb.Infrastructure.Data.CatalogContext" \
  "Identity/Migrations=Microsoft.eShopWeb.Infrastructure.Identity.AppIdentityDbContext"
