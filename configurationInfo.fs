FeatureScript ✨; /* Automatically generated version */
// This module is part of the FeatureScript Standard Library and is distributed under the MIT License.
// See the LICENSE tab for the license text.
// Copyright (c) 2013-Present PTC Inc.

import(path : "onshape/std/units.fs", version : "✨");

/**
 * @internal
 *
 * Describes the element a parameter library currently selects. The definitions passed to editing logic map the id of
 * each parameter library parameter to one of these. Editing logic may change `selection.configuration` in the
 * definition it returns to change the selected configuration. A changed quantity input is written back as
 * its value in the units of its current value, or else the document's units, replacing its expression.
 *
 * - `selection` is the current [ParameterLibrarySelection].
 * - `selectedConfigurationInfo` describes the element's configuration inputs, including their types.
 * - `selectedTable`, if the element's variable values were precomputed, has one row per selectable configuration.
 *   Each row maps the ids of the inputs visible in that configuration to their values in `configuration`, as in
 *   [ParameterLibrarySelection], and variable names to their values in `values`. Otherwise `selectedTable` is
 *   undefined.
 *
 * For example, for an element with a `size` enum input and a `fine` boolean input that is only visible for size `m6`:
 * ```
 * {
 *     "selection" : { "path" : [...], "configuration" : { "size" : "m6", "fine" : true } } as ParameterLibrarySelection,
 *     "selectedConfigurationInfo" : ...,
 *     "selectedTable" : [
 *         { "configuration" : { "size" : "m5" }, "values" : { "holeDiameter" : 4.2 * millimeter } },
 *         { "configuration" : { "size" : "m6", "fine" : false }, "values" : { "holeDiameter" : 5 * millimeter } },
 *         { "configuration" : { "size" : "m6", "fine" : true }, "values" : { "holeDiameter" : 5.2 * millimeter } }
 *     ]
 * }
 * ```
 * The values of the current selection are those of the row whose `configuration` entries all match
 * `selection.configuration`.
 */
export type ParameterLibraryElementInfo typecheck canBeParameterLibraryElementInfo;

predicate canBeParameterLibraryElementInfo(value)
{
    value is map;
    value.selection is ParameterLibrarySelection;
    value.selectedConfigurationInfo is ConfigurationInfo;
    value.selectedTable == undefined || canBeParameterLibraryTable(value.selectedTable);
}

predicate canBeParameterLibraryTable(value)
{
    value is array;
    for (var row in value)
    {
        row is map;
        isConfigurationValueMap(row.configuration);
        row.values is map;
        for (var entry in row.values)
            entry.key is string;
    }
}

/**
 * @internal
 *
 * `path` holds the ids of the library nodes leading to the selected element. `configuration` maps the id of each
 * configuration input of the element to its selected option id for enum inputs, or otherwise its value as a feature
 * definition would hold it: a boolean, a string, or the value of a quantity input's expression (`undefined` if the
 * expression cannot be evaluated).
 */
export type ParameterLibrarySelection typecheck canBeParameterLibrarySelection;

predicate canBeParameterLibrarySelection(value)
{
    value is map;
    value.path is array;
    for (var nodeId in value.path)
        nodeId is string;
    value.configuration is map;
    for (var entry in value.configuration)
        entry.key is string;
}

predicate isConfigurationValueMap(value)
{
    value is map;
    for (var entry in value)
    {
        entry.key is string;
        entry.value is string || entry.value is boolean;
    }
}

/**
 * @internal
 */
export type TabLibraryInfo typecheck canBeTabLibraryInfo;

predicate canBeTabLibraryInfo(value)
{
    value is map;
    value.tabs is array;
    for (var tab in value.tabs)
        tab is TabInfo;
}

/**
 * @internal
 */
export type TabInfo typecheck canBeTabInfo;

predicate canBeTabInfo(value)
{
    value is map;
    value.elementId is string;
    value.configuration is ConfigurationInfo;
}

/**
 * @internal
 */
export type ConfigurationInfo typecheck canBeConfigurationInfo;

predicate canBeConfigurationInfo(value)
{
    value is map;
    value.inputs is array;
    for (var input in value.inputs)
        input is ConfigurationInputInfo;
}

/**
 * @internal
 */
export enum ConfigurationInputType
{
    ENUM,
    BOOLEAN,
    LENGTH,
    ANGLE,
    INTEGER,
    REAL,
    STRING
}

/**
 * @internal
 */
export type ConfigurationInputInfo typecheck canBeConfigurationInputInfo;

predicate canBeConfigurationInputInfo(value)
{
    value is map;
    value.id is string;
    value.name is string;
    value.excludeFromProperties is boolean;
    value.inputType is ConfigurationInputType;
    switch (value.inputType)
    {
        ConfigurationInputType.ENUM : canBeEnumConfigurationInputInfo(value),
        ConfigurationInputType.BOOLEAN : canBeBooleanConfigurationInputInfo(value),
        ConfigurationInputType.LENGTH : canBeLengthConfigurationInputInfo(value),
        ConfigurationInputType.ANGLE : canBeAngleConfigurationInputInfo(value),
        ConfigurationInputType.INTEGER : canBeNumberConfigurationInputInfo(value),
        ConfigurationInputType.REAL : canBeNumberConfigurationInputInfo(value),
        ConfigurationInputType.STRING : canBeStringConfigurationInputInfo(value)
    };
}

predicate canBeEnumConfigurationInputInfo(value)
{
    value.defaultValue is string; // an id of one of the options
    for (var option in value.options)
        option is ConfigurationEnumOptionInfo;
}

predicate canBeBooleanConfigurationInputInfo(value)
{
    value.defaultValue is boolean;
}

predicate canBeStringConfigurationInputInfo(value)
{
    value.defaultValue is string;
}

predicate canBeNumberConfigurationInputInfo(value)
{
    hasBounds(value);
}

predicate canBeLengthConfigurationInputInfo(value)
{
    hasBounds(value);
    isLength(value.units);
}

predicate canBeAngleConfigurationInputInfo(value)
{
    hasBounds(value);
    isAngle(value.units);
}

predicate hasBounds(value is map)
{
    value.defaultValue is number;
    value.minValue is number;
    value.maxValue is number;
}

/**
 * @internal
 */
export type ConfigurationEnumOptionInfo typecheck canBeConfigurationEnumOptionInfo;

predicate canBeConfigurationEnumOptionInfo(value)
{
    value is map;
    value.id is string;
    value.name is string;
    // May also have an associatedValue
}

