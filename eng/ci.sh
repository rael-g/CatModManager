#!/usr/bin/env bash
. "$(dirname "$0")/env.sh"

build_or_stop

t=FullyQualifiedName
n=CatModManager.Tests
drawn=Category!=Visual

start tests-ui         tests "$t~$n.Ui.&$t!~$n.Ui.ViewModels.&$drawn"
start tests-viewmodels tests "$t~$n.Ui.ViewModels.&$drawn"
start tests-core       tests "$t~$n.Core.&$drawn"
start tests-rest       tests "$t!~$n.Ui.&$t!~$n.Core.&$drawn"
start visual           tests "Category=Visual"
start hooks            bash "$root/eng/test-hooks.sh"
start app              bash "$root/eng/app.sh"
start api              env CMM_NO_BUILD=1 bash "$root/eng/api.sh"
start packages         bash "$root/eng/packages.sh"
start publish          bash "$root/eng/test-publish.sh"

report
