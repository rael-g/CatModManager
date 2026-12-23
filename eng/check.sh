#!/usr/bin/env bash
. "$(dirname "$0")/env.sh"

build_or_stop

start tests-in-memory  tests 'Category!=integration'

report
