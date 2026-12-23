#!/usr/bin/env bash
. "$(dirname "$0")/env.sh"

build_or_stop

t=FullyQualifiedName
n=CatModManager.Tests

start tests-ui         tests "$t~$n.Ui.&$t!~$n.Ui.ViewModels."
start tests-viewmodels tests "$t~$n.Ui.ViewModels."
start tests-core       tests "$t~$n.Core."
start tests-rest       tests "$t!~$n.Ui.&$t!~$n.Core."
start hooks            bash "$root/eng/test-hooks.sh"

report
